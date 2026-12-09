using System;
using System.Collections.Generic;

// Spec-02 runtime terrain store: a coarse tiled base plus sparse
// per-cell feature objects, behind ITerrainQueries. The base is a 5 m
// int16-decimeter grid with shared tile edges and fixed-diagonal planar
// interpolation in integer centimeters (same convention as Sim.Core's
// Heightfield). Features are small rect records (id, kind, bounds, ground,
// flags) that override base cells exactly where painted, so a trench,
// wall, or berm costs storage proportional to its own area instead of a
// full dense raster. MapData keeps its dense raster for legacy paths;
// new code should depend only on ITerrainQueries.
// Pure C#, no UnityEngine, C# 5 clean so the headless CodeDom gates compile it.
namespace OCP
{
    public enum TerrainFeatureKind : byte
    {
        None = 0,
        Trench = 1,
        Ditch = 2,
        Berm = 3,
        Obstacle = 4,
        Revetment = 5,
        Surface = 6
    }

    [Flags]
    public enum TerrainFeatureFlags : byte
    {
        None = 0,
        BlocksMovement = 1,
        BlocksVision = 2,
        BlocksRays = 4
    }

    // Coarse tiled base heightfield. Samples are decimeters; shared tile
    // edges mean the last sample row/column of a tile is the first of the
    // next tile's. Queries clamp to the map like MapData does.
    public sealed class TiledBaseTerrain
    {
        public const int SampleMeters = 5;
        public const int SampleCm = 500;
        public const int TileMeters = 1000;

        readonly int widthM;
        readonly int heightM;
        readonly int stride;
        readonly short[] samples;
        int maxElevationDm;
        uint revision;

        public int WidthM { get { return widthM; } }
        public int HeightM { get { return heightM; } }
        public int SampleCount { get { return samples.Length; } }
        public uint Revision { get { return revision; } }

        public int MaximumElevationCm
        {
            get { return maxElevationDm * 10; }
        }

        public TiledBaseTerrain(int widthM, int heightM)
        {
            if (widthM <= 0 || heightM <= 0)
                throw new ArgumentOutOfRangeException("widthM", "Base dimensions must be positive.");
            this.widthM = widthM;
            this.heightM = heightM;
            int nx = (widthM * 100 + SampleCm - 1) / SampleCm;
            int ny = (heightM * 100 + SampleCm - 1) / SampleCm;
            if (nx < 1) nx = 1;
            if (ny < 1) ny = 1;
            stride = nx + 1;
            samples = new short[(nx + 1) * (ny + 1)];
        }

        int Rows
        {
            get { return samples.Length / stride; }
        }

        public short SampleDm(int sx, int sy)
        {
            if (sx < 0) sx = 0;
            if (sy < 0) sy = 0;
            if (sx >= stride) sx = stride - 1;
            if (sy >= Rows) sy = Rows - 1;
            return samples[sy * stride + sx];
        }

        public void SetSample(int sx, int sy, short dm)
        {
            if (sx < 0 || sy < 0 || sx >= stride || sy >= Rows)
                throw new ArgumentOutOfRangeException("sx", "Sample lies outside the base lattice.");
            samples[sy * stride + sx] = dm;
            if (dm > maxElevationDm)
                maxElevationDm = dm;
            revision++;
        }

        // Fixed-diagonal planar interpolation in integer centimeters.
        // Mirrors Sim.Core.Heightfield.BoundaryElevationCm: the southwest to
        // northeast diagonal is the shared crease of both triangles.
        public int HeightCm(int xCm, int yCm)
        {
            int maxX = widthM * 100 - 1;
            int maxY = heightM * 100 - 1;
            if (xCm < 0) xCm = 0;
            if (xCm > maxX) xCm = maxX;
            if (yCm < 0) yCm = 0;
            if (yCm > maxY) yCm = maxY;
            int nx = stride - 1;
            int ny = Rows - 1;
            int column = xCm / SampleCm;
            if (column > nx - 1) column = nx - 1;
            if (column < 0) column = 0;
            int row = yCm / SampleCm;
            if (row > ny - 1) row = ny - 1;
            if (row < 0) row = 0;
            int index = row * stride + column;
            int dx = xCm - column * SampleCm;
            int dy = yCm - row * SampleCm;
            int spread = dx >= dy ? dx : dy;
            int narrow = dx >= dy ? dy : dx;
            long southwest = (long)samples[index] * 10L;
            long northeast = (long)samples[index + stride + 1] * 10L;
            long weighted = southwest * (SampleCm - spread) + northeast * narrow;
            if (dx >= dy)
                weighted += (long)samples[index + 1] * 10L * (dx - dy);
            else
                weighted += (long)samples[index + stride] * 10L * (dy - dx);
            return (int)(weighted / SampleCm);
        }
    }

    // One sparse terrain feature: an axis-aligned meter bbox with per-cell
    // short heights (whole meters, matching MapData cell semantics) and a
    // full MapData ground byte per cell (terrain type, vegetation, tracks,
    // soft/dry flags). The bbox is half-open [X0,X1) x [Z0,Z1).
    public sealed class TerrainFeature
    {
        public uint Id;
        public TerrainFeatureKind Kind;
        public int X0;
        public int Z0;
        public int X1;
        public int Z1;
        public int SpacingCm;
        public short[] HeightsM;
        public byte[] Ground;
        public TerrainFeatureFlags Flags;
        public ushort Material;

        public int WidthCells
        {
            get { return X1 - X0; }
        }

        public int HeightCells
        {
            get { return Z1 - Z0; }
        }
    }

    // Sparse owned-cell registry backing the composite. Each map cell is
    // covered by at most one feature; painting over a covered cell replaces
    // that cell's data in place, and cells restored to the base value drop
    // their feature so empty ground costs nothing.
    public sealed class TerrainFeatureSet
    {
        readonly List<TerrainFeature> patches = new List<TerrainFeature>();
        readonly Dictionary<long, int> cellOwner = new Dictionary<long, int>();
        readonly int widthM;
        readonly int heightM;
        uint nextId = 1;
        uint revision;

        public int Count { get { return patches.Count; } }
        public uint Revision { get { return revision; } }

        public TerrainFeatureSet(int widthM, int heightM)
        {
            if (widthM <= 0 || heightM <= 0)
                throw new ArgumentOutOfRangeException("widthM", "Feature set dimensions must be positive.");
            this.widthM = widthM;
            this.heightM = heightM;
        }

        static long CellKey(int x, int z)
        {
            return ((long)(uint)x << 32) | (uint)z;
        }

        public bool TryGetCell(int x, int z, out TerrainFeature feature, out int cellIndex)
        {
            int slot;
            if (cellOwner.TryGetValue(CellKey(x, z), out slot))
            {
                feature = patches[slot];
                cellIndex = (z - feature.Z0) * (feature.X1 - feature.X0) + (x - feature.X0);
                return true;
            }
            feature = null;
            cellIndex = -1;
            return false;
        }

        // Adds a caller-built patch. Rejects null, empty, or out-of-bounds
        // patches, non-dividing spacing, duplicate ids, and any overlap with
        // covered cells. Assigns an id when the patch carries 0.
        public bool TryAdd(TerrainFeature patch)
        {
            if (patch == null)
                return false;
            if (patch.X0 < 0 || patch.Z0 < 0 || patch.X1 <= patch.X0 || patch.Z1 <= patch.Z0)
                return false;
            if (patch.X1 > widthM || patch.Z1 > heightM)
                return false;
            if (patch.SpacingCm != 100)
                return false;
            int w = patch.X1 - patch.X0;
            int h = patch.Z1 - patch.Z0;
            if (patch.HeightsM == null || patch.Ground == null)
                return false;
            if (patch.HeightsM.Length != w * h || patch.Ground.Length != w * h)
                return false;
            if (patch.Id != 0)
            {
                for (int i = 0; i < patches.Count; i++)
                {
                    if (patches[i].Id == patch.Id)
                        return false;
                }
            }
            else
            {
                patch.Id = nextId;
                nextId++;
            }
            for (int z = patch.Z0; z < patch.Z1; z++)
            {
                for (int x = patch.X0; x < patch.X1; x++)
                {
                    if (cellOwner.ContainsKey(CellKey(x, z)))
                        return false;
                }
            }
            int slot = patches.Count;
            patches.Add(patch);
            for (int z = patch.Z0; z < patch.Z1; z++)
            {
                for (int x = patch.X0; x < patch.X1; x++)
                    cellOwner[CellKey(x, z)] = slot;
            }
            revision++;
            return true;
        }

        // Removes one covered cell. Single-cell patches vanish; larger rects
        // split into up-to-four surviving rects around the hole, each keeping
        // the original id (same logical feature) except split-offs, which get
        // fresh ids.
        public bool RemoveCell(int x, int z)
        {
            int slot;
            if (!cellOwner.TryGetValue(CellKey(x, z), out slot))
                return false;
            TerrainFeature patch = patches[slot];
            cellOwner.Remove(CellKey(x, z));
            int w = patch.X1 - patch.X0;
            int h = patch.Z1 - patch.Z0;
            if (w * h <= 1)
            {
                int last = patches.Count - 1;
                if (slot != last)
                {
                    patches[slot] = patches[last];
                    Reindex(patches[slot], slot);
                }
                patches.RemoveAt(last);
                revision++;
                return true;
            }
            List<TerrainFeature> kept = new List<TerrainFeature>();
            AddSplit(kept, patch, patch.X0, patch.Z0, patch.X1, patch.Z1, x, z);
            patches.RemoveAt(slot);
            for (int i = 0; i < kept.Count; i++)
            {
                TerrainFeature piece = kept[i];
                if (i > 0)
                {
                    piece.Id = nextId;
                    nextId++;
                }
                patches.Add(piece);
            }
            // Fix slots shifted by the removal (covers appended pieces too).
            for (int i = slot; i < patches.Count; i++)
                Reindex(patches[i], i);
            revision++;
            return true;
        }

        void Reindex(TerrainFeature patch, int slot)
        {
            for (int z = patch.Z0; z < patch.Z1; z++)
            {
                for (int x = patch.X0; x < patch.X1; x++)
                    cellOwner[CellKey(x, z)] = slot;
            }
        }

        void AddSplit(List<TerrainFeature> kept, TerrainFeature patch, int x0, int z0, int x1, int z1, int hx, int hz)
        {
            if (x0 < hx)
                kept.Add(Slice(patch, x0, z0, hx, z1));
            if (hx + 1 < x1)
                kept.Add(Slice(patch, hx + 1, z0, x1, z1));
            int bx0 = x0 > hx ? x0 : hx;
            int bx1 = x1 < hx + 1 ? x1 : hx + 1;
            if (bx0 < bx1 && z0 < hz)
                kept.Add(Slice(patch, bx0, z0, bx1, hz));
            if (bx0 < bx1 && hz + 1 < z1)
                kept.Add(Slice(patch, bx0, hz + 1, bx1, z1));
        }

        TerrainFeature Slice(TerrainFeature patch, int x0, int z0, int x1, int z1)
        {
            int w = x1 - x0;
            int h = z1 - z0;
            TerrainFeature piece = new TerrainFeature();
            piece.Id = patch.Id;
            piece.Kind = patch.Kind;
            piece.X0 = x0;
            piece.Z0 = z0;
            piece.X1 = x1;
            piece.Z1 = z1;
            piece.SpacingCm = patch.SpacingCm;
            piece.HeightsM = new short[w * h];
            piece.Ground = new byte[w * h];
            piece.Flags = patch.Flags;
            piece.Material = patch.Material;
            for (int z = z0; z < z1; z++)
            {
                for (int x = x0; x < x1; x++)
                {
                    int from = (z - patch.Z0) * (patch.X1 - patch.X0) + (x - patch.X0);
                    int to = (z - z0) * w + (x - x0);
                    piece.HeightsM[to] = patch.HeightsM[from];
                    piece.Ground[to] = patch.Ground[from];
                }
            }
            return piece;
        }
    }

    // CompositeTerrain implements ITerrainQueries over a coarse tiled base
    // plus sparse per-cell feature overrides. Every query mirrors MapData
    // cell-for-cell: clamped HeightAt, same passability and speed-profile
    // rules, same 0.5m ray march and segment walk, same wreck raising.
    // Cells without a feature read the interpolated base, so untouched
    // ground costs nothing beyond the base lattice.
    public sealed class CompositeTerrain : ITerrainQueries, IShotOcclusion, IExplosionTerrain
    {
        readonly TiledBaseTerrain baseTerrain;
        readonly TerrainFeatureSet features;
        readonly int widthM;
        readonly int heightM;
        readonly HashSet<int> sharpSurface = new HashSet<int>();
        int maxElevation;

        public CompositeTerrain(int widthM, int heightM)
        {
            if (widthM <= 0 || heightM <= 0)
                throw new ArgumentOutOfRangeException("widthM", "Composite dimensions must be positive.");
            this.widthM = widthM;
            this.heightM = heightM;
            baseTerrain = new TiledBaseTerrain(widthM, heightM);
            features = new TerrainFeatureSet(widthM, heightM);
        }

        public TiledBaseTerrain Base { get { return baseTerrain; } }
        public int FeatureCount { get { return features.Count; } }
        public uint Revision { get { return features.Revision; } }

        public int Width { get { return widthM; } }
        public int Height { get { return heightM; } }
        public int MaxElevation { get { return maxElevation; } }
        public float MaximumElevationM { get { return maxElevation; } }

        public bool InBounds(int x, int z)
        {
            return x >= 0 && z >= 0 && x < widthM && z < heightM;
        }

        static short RoundCmToM(int cm)
        {
            if (cm >= 0)
                return (short)((cm + 50) / 100);
            return (short)(-((-cm + 50) / 100));
        }

        byte GroundByteAt(int x, int z)
        {
            TerrainFeature f;
            int i;
            if (features.TryGetCell(x, z, out f, out i))
                return f.Ground[i];
            return 0;
        }

        public short HeightAt(int x, int z)
        {
            if (x < 0) x = 0;
            if (x >= widthM) x = widthM - 1;
            if (z < 0) z = 0;
            if (z >= heightM) z = heightM - 1;
            TerrainFeature f;
            int i;
            if (features.TryGetCell(x, z, out f, out i))
                return f.HeightsM[i];
            return RoundCmToM(baseTerrain.HeightCm(x * 100 + 50, z * 100 + 50));
        }

        public TerrainType TerrainAt(int x, int z)
        {
            if (!InBounds(x, z))
                return TerrainType.Impassable;
            return (TerrainType)(GroundByteAt(x, z) & MapData.BaseMask);
        }

        public bool IsRough(int x, int z)
        {
            return TerrainAt(x, z) == TerrainType.Rough;
        }

        public bool HasTracks(int x, int z)
        {
            if (!InBounds(x, z))
                return false;
            return (GroundByteAt(x, z) & MapData.TracksFlag) != 0;
        }

        public bool HasSharpSurface(int x, int z)
        {
            return InBounds(x, z) && sharpSurface.Contains(z * widthM + x);
        }

        public void MarkSharpSurface(int x0, int z0, int x1, int z1)
        {
            for (int z = Math.Max(0, z0); z <= Math.Min(heightM - 1, z1); z++)
            for (int x = Math.Max(0, x0); x <= Math.Min(widthM - 1, x1); x++)
                sharpSurface.Add(z * widthM + x);
        }

        public VegLevel VegAt(int x, int z)
        {
            if (!InBounds(x, z))
                return VegLevel.None;
            byte v = (byte)(GroundByteAt(x, z) & MapData.VegMask);
            if (v == MapData.VegThickFlag)
                return VegLevel.Thick;
            if (v == MapData.VegLightFlag)
                return VegLevel.Light;
            return VegLevel.None;
        }

        public bool IsPassable(int x, int z)
        {
            TerrainType ground = TerrainAt(x, z);
            return ground != TerrainType.Impassable && ground != TerrainType.WaterDeep;
        }

        public int SpeedProfileAt(int x, int z)
        {
            if (!InBounds(x, z))
                return MapData.ImpassableProfile;
            byte cell = GroundByteAt(x, z);
            return MapData.SpeedProfileIndex((TerrainType)(cell & MapData.BaseMask),
                (VegLevel)((cell & MapData.VegMask) >> 3),
                (cell & MapData.SoftFlag) != 0,
                (cell & MapData.WetFlag) != 0);
        }

        public float MoveCostAt(int x, int z)
        {
            float cost = MapData.MoveCost(TerrainAt(x, z));
            if (float.IsPositiveInfinity(cost))
                return cost;
            if (IsRough(x, z))
                cost *= 4f;
            if (VegAt(x, z) != VegLevel.None)
                cost *= 2f;
            return cost;
        }

        public bool CanTraverse(float fromX, float fromZ, float toX, float toZ)
        {
            int x = (int)fromX;
            int z = (int)fromZ;
            int endX = (int)toX;
            int endZ = (int)toZ;
            if (x == endX && z == endZ)
                return IsPassable(x, z);
            int stepX = Math.Sign(endX - x);
            int stepZ = Math.Sign(endZ - z);
            float strideX = stepX == 0 ? float.PositiveInfinity : 1f / Math.Abs(toX - fromX);
            float strideZ = stepZ == 0 ? float.PositiveInfinity : 1f / Math.Abs(toZ - fromZ);
            float nextX = stepX == 0 ? strideX : Math.Abs((stepX > 0 ? x + 1 : x) - fromX) * strideX;
            float nextZ = stepZ == 0 ? strideZ : Math.Abs((stepZ > 0 ? z + 1 : z) - fromZ) * strideZ;
            while (x != endX || z != endZ)
            {
                bool crossesX = nextX <= nextZ;
                bool crossesZ = nextZ <= nextX;
                if (crossesX && crossesZ && (!IsPassable(x + stepX, z) || !IsPassable(x, z + stepZ)))
                    return false;
                if (crossesX)
                {
                    x += stepX;
                    nextX = x == endX ? float.PositiveInfinity : nextX + strideX;
                }
                if (crossesZ)
                {
                    z += stepZ;
                    nextZ = z == endZ ? float.PositiveInfinity : nextZ + strideZ;
                }
                if (!IsPassable(x, z))
                    return false;
            }
            return true;
        }

        public bool RayTerrain(float ox, float oy, float oz,
            float dx, float dy, float dz, float maxDist, out float hitDist)
        {
            hitDist = maxDist;
            for (float t = 0.5f; t <= maxDist; t += 0.5f)
            {
                int x = (int)(ox + dx * t);
                int z = (int)(oz + dz * t);
                if (!InBounds(x, z))
                    return false;
                if (oy + dy * t <= HeightAt(x, z))
                {
                    hitDist = t;
                    return true;
                }
            }
            return false;
        }

        // Shot occlusion mirrors MapData exactly: same stepped-surface DDA and
        // same sky early-out, so tracers stop on the same walls on both stores.
        public float FirstBlocker(DirectShot shot, float limit)
        {
            return FirstTerrainContact(shot.ox, shot.oy, shot.oz, shot.dx, shot.dy, shot.dz, limit);
        }

        public float FirstTerrainContact(float ox, float oy, float oz,
            float dx, float dy, float dz, float limit)
        {
            if (limit <= 0f || (oy >= maxElevation &&
                (double)oy + dy * (double)limit >= maxElevation))
                return float.PositiveInfinity;

            double entry = 0, exit = limit;
            if (!ClipMapAxis(ox, dx, widthM, ref entry, ref exit) ||
                !ClipMapAxis(oz, dz, heightM, ref entry, ref exit) || entry >= exit)
                return float.PositiveInfinity;

            int stepX = Math.Sign(dx);
            int stepZ = Math.Sign(dz);
            int x = EnteredCell(ox + dx * entry, stepX, widthM);
            int z = EnteredCell(oz + dz * entry, stepZ, heightM);
            while (InBounds(x, z))
            {
                double crossX = stepX == 0 ? double.PositiveInfinity :
                    ((stepX > 0 ? x + 1 : x) - (double)ox) / dx;
                double crossZ = stepZ == 0 ? double.PositiveInfinity :
                    ((stepZ > 0 ? z + 1 : z) - (double)oz) / dz;
                double end = Math.Min(exit, Math.Min(crossX, crossZ));
                if (end > entry)
                {
                    double top = HeightAt(x, z);
                    double startY = oy + dy * entry;
                    if (startY < top) return (float)entry;
                    if (dy < 0f && oy + dy * end < top)
                        return (float)Math.Max(entry, (top - oy) / dy);
                }

                if (end >= exit) break;
                if (crossX <= crossZ) x += stepX;
                if (crossZ <= crossX) z += stepZ;
                entry = Math.Max(entry, end);
            }
            return float.PositiveInfinity;
        }

        static bool ClipMapAxis(float start, float direction, int size, ref double entry, ref double exit)
        {
            if (direction == 0f) return start >= 0f && start < size;
            double a = -start / (double)direction;
            double b = (size - (double)start) / direction;
            entry = Math.Max(entry, Math.Min(a, b));
            exit = Math.Min(exit, Math.Max(a, b));
            return entry < exit;
        }

        static int EnteredCell(double position, int step, int size)
        {
            double cell = Math.Floor(position);
            if (step < 0 && cell == position) cell--;
            return (int)Math.Max(0, Math.Min(size - 1, cell));
        }

        // Blast exposure mirrors MapData exactly: the same per-cell march
        // tracks the maximum height excess over the lower endpoint, so cover
        // reads the same on both stores.
        public float TerrainObstruction(float x0, float y0, float z0,
            float x1, float y1, float z1, float limit)
        {
            if (Math.Min(y0, y1) >= maxElevation)
                return 0f;

            int x = (int)Math.Floor(x0);
            int z = (int)Math.Floor(z0);
            float dx = x1 - x0;
            float dz = z1 - z0;
            int stepX = Math.Sign(dx);
            int stepZ = Math.Sign(dz);
            float strideX = stepX == 0 ? float.PositiveInfinity : 1f / Math.Abs(dx);
            float strideZ = stepZ == 0 ? float.PositiveInfinity : 1f / Math.Abs(dz);
            float nextX = stepX == 0 ? strideX : Math.Abs(x + (stepX > 0 ? 1 : 0) - x0) * strideX;
            float nextZ = stepZ == 0 ? strideZ : Math.Abs(z + (stepZ > 0 ? 1 : 0) - z0) * strideZ;
            float enter = 0f;
            float obstruction = 0f;
            while (InBounds(x, z))
            {
                float exit = Math.Min(1f, Math.Min(nextX, nextZ));
                if (exit > enter)
                {
                    float low = y0 + (y1 - y0) * (y1 < y0 ? exit : enter);
                    obstruction = Math.Max(obstruction, HeightAt(x, z) - low);
                    if (obstruction >= limit)
                        return limit;
                }
                if (exit >= 1f)
                    break;
                if (nextX <= exit)
                {
                    x += stepX;
                    nextX += strideX;
                }
                if (nextZ <= exit)
                {
                    z += stepZ;
                    nextZ += strideZ;
                }
                enter = exit;
            }
            return obstruction;
        }

        public void AddHull(float cx, float cz, float radius)
        {
            if (radius <= 0f)
                return;
            short top = (short)(HeightAt((int)cx, (int)cz) + 1);
            if (top > maxElevation)
                maxElevation = top;
            int r = (int)Math.Ceiling(radius);
            int x0 = (int)Math.Floor(cx - radius);
            int z0 = (int)Math.Floor(cz - radius);
            for (int z = z0; z <= z0 + r * 2 + 1; z++)
            {
                for (int x = x0; x <= x0 + r * 2 + 1; x++)
                {
                    if (!InBounds(x, z))
                        continue;
                    float ddx = (x + 0.5f) - cx;
                    float ddz = (z + 0.5f) - cz;
                    float d = (float)Math.Sqrt(ddx * ddx + ddz * ddz);
                    if (d > radius)
                        continue;
                    if (HeightAt(x, z) >= top)
                        continue;
                    PaintCell(x, z, GroundByteAt(x, z), top,
                        TerrainFeatureKind.Berm,
                        TerrainFeatureFlags.BlocksVision | TerrainFeatureFlags.BlocksRays);
                }
            }
        }

    // COMPOSITE-PART2
        void PaintCell(int x, int z, byte ground, short height, TerrainFeatureKind kind, TerrainFeatureFlags flags)
        {
            if (!InBounds(x, z))
                return;
            byte baseGround = 0;
            short baseHeight = RoundCmToM(baseTerrain.HeightCm(x * 100 + 50, z * 100 + 50));
            TerrainFeature existing;
            int index;
            if (ground == baseGround && height == baseHeight)
            {
                if (features.TryGetCell(x, z, out existing, out index))
                    features.RemoveCell(x, z);
                return;
            }
            if (features.TryGetCell(x, z, out existing, out index))
            {
                existing.Ground[index] = ground;
                existing.HeightsM[index] = height;
                if (height > maxElevation)
                    maxElevation = height;
                return;
            }
            TerrainFeature patch = new TerrainFeature();
            patch.Kind = kind;
            patch.X0 = x;
            patch.Z0 = z;
            patch.X1 = x + 1;
            patch.Z1 = z + 1;
            patch.SpacingCm = 100;
            patch.HeightsM = new short[1];
            patch.HeightsM[0] = height;
            patch.Ground = new byte[1];
            patch.Ground[0] = ground;
            patch.Flags = flags;
            patch.Material = 0;
            features.TryAdd(patch);
            if (height > maxElevation)
                maxElevation = height;
        }

        public void SetCell(int x, int z, TerrainType terrain, short height)
        {
            SetCell(x, z, terrain, height, false, false);
        }

        public void SetCell(int x, int z, TerrainType terrain, short height, bool soft, bool wet)
        {
            if (!InBounds(x, z))
                return;
            if (sharpSurface.Count != 0)
                sharpSurface.Remove(z * widthM + x);
            byte b = (byte)terrain;
            if (terrain == TerrainType.Even || terrain == TerrainType.Rough || terrain == TerrainType.Road)
            {
                if (soft)
                    b |= MapData.SoftFlag;
                if (wet)
                    b |= MapData.WetFlag;
            }
            PaintCell(x, z, b, height, TerrainFeatureKind.Surface, TerrainFeatureFlags.None);
            if (height > maxElevation)
                maxElevation = height;
        }

        public void SetOverlays(int x, int z, bool rough, VegLevel veg, bool tracks)
        {
            if (!InBounds(x, z))
                return;
            TerrainType ground = (TerrainType)(GroundByteAt(x, z) & MapData.BaseMask);
            if (ground != TerrainType.Even && ground != TerrainType.Rough)
                return;
            byte b = (byte)(GroundByteAt(x, z) & (MapData.SoftFlag | MapData.WetFlag));
            if (rough)
                b |= (byte)TerrainType.Rough;
            else
                b |= (byte)TerrainType.Even;
            if (veg == VegLevel.Light)
                b |= MapData.VegLightFlag;
            else if (veg == VegLevel.Thick)
                b |= MapData.VegThickFlag;
            if (tracks)
                b |= MapData.TracksFlag;
            PaintCell(x, z, b, HeightAt(x, z), TerrainFeatureKind.Surface, TerrainFeatureFlags.None);
        }

        public void FillRect(int x0, int z0, int x1, int z1, TerrainType terrain, short height)
        {
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                    SetCell(x, z, terrain, height);
            }
        }

        public void FillCircle(int cx, int cz, int radius, TerrainType terrain, short height)
        {
            for (int z = cz - radius; z <= cz + radius; z++)
            {
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    int dx = x - cx;
                    int dz = z - cz;
                    if (dx * dx + dz * dz <= radius * radius)
                        SetCell(x, z, terrain, height);
                }
            }
        }

        // Paints overlays without touching base or height.
        public void OverlayCircle(int cx, int cz, int radius, bool rough, VegLevel veg)
        {
            for (int z = cz - radius; z <= cz + radius; z++)
            {
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    int dx = x - cx;
                    int dz = z - cz;
                    if (dx * dx + dz * dz > radius * radius)
                        continue;
                    if (!InBounds(x, z))
                        continue;
                    bool tracks = HasTracks(x, z);
                    SetOverlays(x, z, rough, veg, tracks);
                }
            }
        }

        // Trench port: same zig-zag leg walk, sidewall rule, floor depth,
        // open-south step, and sharp lip marks as MapData.TrenchLine, but each
        // cut cell becomes a 1m Trench feature instead of a raster write.
        public void TrenchLine(float x0, float z0, float x1, float z1, bool openSouth)
        {
            float dx = x1 - x0;
            float dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f)
                return;
            int legs = Math.Max(1, (int)Math.Round(len / 10f));
            float px = -dz / len;
            float pz = dx / len;
            HashSet<int> cut = new HashSet<int>();
            float wx = x0;
            float wz = z0;
            for (int i = 1; i <= legs; i++)
            {
                float t = (float)i / legs;
                float bx = x0 + dx * t;
                float bz = z0 + dz * t;
                float off = 0f;
                if (i < legs)
                    off = (i % 2 == 1) ? 2f : -2f;
                float nx = bx + px * off;
                float nz = bz + pz * off;
                if (off != 0f && (!InBounds((int)nx, (int)nz) || !IsPassable((int)nx, (int)nz)))
                {
                    nx = bx;
                    nz = bz;
                }
                CutTrenchLeg(wx, wz, nx, nz, cut, openSouth);
                wx = nx;
                wz = nz;
            }
        }

        void CutTrenchLeg(float x0, float z0, float x1, float z1, HashSet<int> cut, bool openSouth)
        {
            float dx = x1 - x0;
            float dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.01f)
                return;
            float px = -dz / len;
            float pz = dx / len;
            int steps = (int)Math.Ceiling(len / 0.5f);
            for (int s = 0; s <= steps; s++)
            {
                int x = (int)(x0 + dx * s / steps);
                int z = (int)(z0 + dz * s / steps);
                if (!IsPassable(x, z))
                    continue;
                if (!cut.Add(z * Width + x))
                    continue;
                int ax = (int)(x + 0.5f + px);
                int az = (int)(z + 0.5f + pz);
                int bxx = (int)(x + 0.5f - px);
                int bzz = (int)(z + 0.5f - pz);
                float floor = (float)HeightAt(x, z) - 3f;
                int refs = 0;
                float lowest = float.MaxValue;
                if (InBounds(ax, az) && !cut.Contains(az * Width + ax))
                {
                    lowest = HeightAt(ax, az);
                    refs++;
                }
                if (InBounds(bxx, bzz) && !cut.Contains(bzz * Width + bxx))
                {
                    float h = HeightAt(bxx, bzz);
                    if (refs == 0 || h < lowest)
                        lowest = h;
                    refs++;
                }
                if (refs > 0)
                    floor = lowest - 3f;
                PaintCell(x, z, (byte)TerrainType.Open, (short)floor,
                    TerrainFeatureKind.Trench,
                    TerrainFeatureFlags.BlocksVision | TerrainFeatureFlags.BlocksRays);
                sharpSurface.Add(z * Width + x);
                if (openSouth)
                    OpenSouthStep(x, z);
            }
        }

        void OpenSouthStep(int x, int z)
        {
            int nz = z - 1;
            if (!InBounds(x, nz))
                return;
            if (HeightAt(x, nz) <= -1)
                return;
            byte t = (byte)((TerrainType)(GroundByteAt(x, nz) & MapData.BaseMask));
            if (!IsPassable(x, nz))
                return;
            PaintCell(x, nz, t, -1, TerrainFeatureKind.Trench,
                TerrainFeatureFlags.BlocksVision | TerrainFeatureFlags.BlocksRays);
            sharpSurface.Add(nz * Width + x);
        }
    }
}
