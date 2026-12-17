// Battlefield data: full-resolution height + terrain grids. Pure C#.
// Full map is 5000x5000 1m cells (25M): short heights (50MB) + byte
// terrain (25MB). Row-major, x runs fastest. Y-up; cell (x,z) spans
// [x,x+1) x [z,z+1) with simulation height in whole meters.
// Out-of-bounds reads as Impassable so
// units stay in.
//
// Terrain byte: bits 0-2 ground category, 3-4 vegetation, 5 tracks,
// 6 soft soil, 7 wet ground. Only even/rough ground carries vegetation.
using System;

namespace OCP
{
    public enum TerrainType : byte { Even = 0, Open = Even, Road, Impassable, Rough, Water1m, WaterDeep }

    public enum VegLevel : byte { None, Light, Thick }

    public interface IExplosionTerrain
    {
        float MaximumElevationM { get; }
        float TerrainObstruction(float x0, float y0, float z0, float x1, float y1, float z1, float limit);
    }

    public sealed class MapData : IShotOcclusion, IExplosionTerrain, ITerrainQueries
    {
        public int Width { get { return width; } }
        public int Height { get { return height; } }

        public const byte BaseMask = 0x07;
        public const byte VegLightFlag = 0x08;
        public const byte VegThickFlag = 0x10;
        public const byte VegMask = 0x18;
        public const byte TracksFlag = 0x20;
        internal const byte SoftFlag = 0x40;
        internal const byte WetFlag = 0x80;
        internal const int ImpassableProfile = 28;
        internal const int DeepWaterProfile = 30;
        internal const int SpeedProfileCount = 31;

        public readonly int width;
        public readonly int height;
        public readonly short[] elevation; // meters above datum
        readonly byte[] terrain; // bitmask, see above
        bool hasPaintedBlockers;
        readonly System.Collections.Generic.HashSet<int> sharpSurface = new System.Collections.Generic.HashSet<int>();
        int maxElevation; // high-water mark, never decreases (safe: stale-high only prunes less)

        // Highest terrain ever written. Monotonic by design: lowering ops
        // (craters, trenches) can't lower it, so the sky ceiling stays valid.
        public float MaximumElevationM { get { return maxElevation; } }

        public int MaxElevation
        {
            get { return maxElevation; }
        }

        public MapData(int width, int height)
        {
            this.width = width;
            this.height = height;
            elevation = new short[width * height];
            terrain = new byte[width * height];
        }

        public int Index(int x, int z)
        {
            return z * width + x;
        }

        public bool InBounds(int x, int z)
        {
            return x >= 0 && z >= 0 && x < width && z < height;
        }

        public short HeightAt(int x, int z)
        {
            if (x < 0)
                x = 0;
            else if (x >= width)
                x = width - 1;
            if (z < 0)
                z = 0;
            else if (z >= height)
                z = height - 1;
            return elevation[z * width + x];
        }

        // The ground is a stepped surface: each cell owns [x,x+1) ? [z,z+1).
        // A ray tangent to a top is clear. A ray entering solid ground stops
        // at the first wall or descending top intersection.
        public float FirstBlocker(DirectShot shot, float limit)
        {
            return FirstTerrainContact(shot.ox, shot.oy, shot.oz, shot.dx, shot.dy, shot.dz, limit);
        }

        public float FirstTerrainContact(float ox, float oy, float oz, float dx, float dy, float dz, float limit)
        {
            if (limit <= 0f || (oy >= maxElevation &&
                (double)oy + dy * (double)limit >= maxElevation))
                return float.PositiveInfinity;

            double entry = 0, exit = limit;
            if (!ClipMapAxis(ox, dx, width, ref entry, ref exit) ||
                !ClipMapAxis(oz, dz, height, ref entry, ref exit) || entry >= exit)
                return float.PositiveInfinity;

            int stepX = Math.Sign(dx);
            int stepZ = Math.Sign(dz);
            int x = EnteredCell(ox + dx * entry, stepX, width);
            int z = EnteredCell(oz + dz * entry, stepZ, height);
            while (InBounds(x, z))
            {
                double crossX = stepX == 0 ? double.PositiveInfinity :
                    ((stepX > 0 ? x + 1 : x) - (double)ox) / dx;
                double crossZ = stepZ == 0 ? double.PositiveInfinity :
                    ((stepZ > 0 ? z + 1 : z) - (double)oz) / dz;
                double end = Math.Min(exit, Math.Min(crossX, crossZ));
                if (end > entry)
                {
                    double top = elevation[Index(x, z)];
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

        internal static bool ClipMapAxis(float start, float direction, int size, ref double entry, ref double exit)
        {
            if (direction == 0f) return start >= 0f && start < size;
            double a = -start / (double)direction;
            double b = (size - (double)start) / direction;
            entry = Math.Max(entry, Math.Min(a, b));
            exit = Math.Min(exit, Math.Max(a, b));
            return entry < exit;
        }

        private static int EnteredCell(double position, int step, int size)
        {
            double cell = Math.Floor(position);
            if (step < 0 && cell == position) cell--;
            return (int)Math.Max(0, Math.Min(size - 1, cell));
        }

        public TerrainType TerrainAt(int x, int z)
        {
            if (!InBounds(x, z))
                return TerrainType.Impassable;
            return (TerrainType)(terrain[z * width + x] & BaseMask);
        }

        public bool IsRough(int x, int z)
        {
            return TerrainAt(x, z) == TerrainType.Rough;
        }

        public bool IsPassable(int x, int z)
        {
            var ground = TerrainAt(x, z);
            return ground != TerrainType.Impassable && ground != TerrainType.WaterDeep;
        }

        public int SpeedProfileAt(int x, int z)
        {
            if (!InBounds(x, z))
                return ImpassableProfile;
            var cell = terrain[z * width + x];
            return SpeedProfileIndex((TerrainType)(cell & BaseMask), (VegLevel)((cell & VegMask) >> 3),
                (cell & SoftFlag) != 0, (cell & WetFlag) != 0);
        }

        internal static int SpeedProfileIndex(TerrainType ground, VegLevel vegetation, bool soft, bool wet)
        {
            var condition = (soft ? 2 : 0) + (wet ? 1 : 0);
            switch (ground)
            {
                case TerrainType.Even: return (int)vegetation * 4 + condition;
                case TerrainType.Rough: return 12 + (int)vegetation * 4 + condition;
                case TerrainType.Road: return 24 + condition;
                case TerrainType.Impassable: return ImpassableProfile;
                case TerrainType.Water1m: return 29;
                case TerrainType.WaterDeep: return DeepWaterProfile;
                default: throw new ArgumentOutOfRangeException("ground");
            }
        }

        // Walk the cells the movement segment crosses, including thin barriers
        // that the coarse flow field does not represent.
        public bool CanTraverse(float fromX, float fromZ, float toX, float toZ)
        {
            var x = (int)fromX;
            var z = (int)fromZ;
            var endX = (int)toX;
            var endZ = (int)toZ;
            if (!hasPaintedBlockers)
                return InBounds(x, z) && InBounds(endX, endZ);
            if (x == endX && z == endZ)
                return IsPassable(x, z);
            var stepX = Math.Sign(endX - x);
            var stepZ = Math.Sign(endZ - z);
            var strideX = stepX == 0 ? float.PositiveInfinity : 1f / Math.Abs(toX - fromX);
            var strideZ = stepZ == 0 ? float.PositiveInfinity : 1f / Math.Abs(toZ - fromZ);
            var nextX = stepX == 0 ? strideX : Math.Abs((stepX > 0 ? x + 1 : x) - fromX) * strideX;
            var nextZ = stepZ == 0 ? strideZ : Math.Abs((stepZ > 0 ? z + 1 : z) - fromZ) * strideZ;
            while (x != endX || z != endZ)
            {
                var crossesX = nextX <= nextZ;
                var crossesZ = nextZ <= nextX;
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

        public VegLevel VegAt(int x, int z)
        {
            if (!InBounds(x, z))
                return VegLevel.None;
            var v = terrain[z * width + x] & VegMask;
            if (v == VegThickFlag)
                return VegLevel.Thick;
            if (v == VegLightFlag)
                return VegLevel.Light;
            return VegLevel.None;
        }

        public bool HasTracks(int x, int z)
        {
            if (!InBounds(x, z))
                return false;
            return (terrain[z * width + x] & TracksFlag) != 0;
        }

        // Sets base + height and clears overlays (repaint semantics).
        public void SetCell(int x, int z, TerrainType terrain, short height,
            bool soft = false, bool wet = false)
        {
            if (!InBounds(x, z))
                return;
            var i = z * width + x;
            if (sharpSurface.Count != 0) sharpSurface.Remove(i);
            if (terrain == TerrainType.Impassable || terrain == TerrainType.WaterDeep)
                hasPaintedBlockers = true;
            this.terrain[i] = (byte)terrain;
            if (terrain == TerrainType.Even || terrain == TerrainType.Rough || terrain == TerrainType.Road)
                this.terrain[i] |= (byte)((soft ? SoftFlag : 0) | (wet ? WetFlag : 0));
            elevation[i] = height;
            if (height > maxElevation)
                maxElevation = height;
        }

        // Raises or lowers the cell height in place, keeping ground, overlays,
        // and soft/wet flags. Used for smooth relief (hills, gullies).
        public void AddHeight(int x, int z, short delta)
        {
            if (!InBounds(x, z) || delta == 0)
                return;
            var i = z * width + x;
            elevation[i] = (short)(elevation[i] + delta);
            if (elevation[i] > maxElevation)
                maxElevation = elevation[i];
        }

        public void SetOverlays(int x, int z, bool rough, VegLevel veg, bool tracks)
        {
            if (!InBounds(x, z))
                return;
            var i = z * width + x;
            var ground = TerrainAt(x, z);
            if (ground != TerrainType.Even && ground != TerrainType.Rough)
                return;
            var b = (byte)((terrain[i] & (SoftFlag | WetFlag))
                | (byte)(rough ? TerrainType.Rough : TerrainType.Even));
            if (veg == VegLevel.Light)
                b |= VegLightFlag;
            else if (veg == VegLevel.Thick)
                b |= VegThickFlag;
            if (tracks)
                b |= TracksFlag;
            terrain[i] = b;
        }

        public void FillRect(int x0, int z0, int x1, int z1, TerrainType terrain, short height)
        {
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                    SetCell(x, z, terrain, height);
            }
        }

        public bool HasSharpSurface(int x, int z)
        {
            return InBounds(x, z) && sharpSurface.Contains(Index(x, z));
        }

        // Rectangular excavations can opt into hard visual edges.
        public void MarkSharpSurface(int x0, int z0, int x1, int z1)
        {
            for (int z = Math.Max(0, z0); z <= Math.Min(height - 1, z1); z++)
            for (int x = Math.Max(0, x0); x <= Math.Min(width - 1, x1); x++)
                sharpSurface.Add(Index(x, z));
        }

        public void FillCircle(int cx, int cz, int radius, TerrainType terrain, short height)
        {
            for (var z = cz - radius; z <= cz + radius; z++)
            {
                for (var x = cx - radius; x <= cx + radius; x++)
                {
                    var dx = x - cx;
                    var dz = z - cz;
                    if (dx * dx + dz * dz <= radius * radius)
                        SetCell(x, z, terrain, height);
                }
            }
        }

        // Paints overlays without touching base or height.
        public void OverlayCircle(int cx, int cz, int radius, bool rough, VegLevel veg)
        {
            for (var z = cz - radius; z <= cz + radius; z++)
            {
                for (var x = cx - radius; x <= cx + radius; x++)
                {
                    var dx = x - cx;
                    var dz = z - cz;
                    if (dx * dx + dz * dz > radius * radius)
                        continue;
                    if (!InBounds(x, z))
                        continue;
                    var tracks = HasTracks(x, z);
                    SetOverlays(x, z, rough, veg, tracks);
                }
            }
        }

        // Movement cost multiplier; +inf when impassable. Road matches
        // open for now. Rough x4 and veg x2 combine multiplicatively;
        // tracks never change cost.
        public static float MoveCost(TerrainType terrain)
        {
            switch (terrain)
            {
                case TerrainType.Open:
                case TerrainType.Road:
                case TerrainType.Rough:
                case TerrainType.Water1m:
                    return 1f;
                default:
                    return float.PositiveInfinity;
            }
        }

        public float MoveCostAt(int x, int z)
        {
            var cost = MoveCost(TerrainAt(x, z));
            if (float.IsPositiveInfinity(cost))
                return cost;
            if (IsRough(x, z))
                cost *= 4f;
            if (VegAt(x, z) != VegLevel.None)
                cost *= 2f;
            return cost;
        }

        // Heightfield march for shot blocking. Steps 0.5m; reports the
        // first step at or under the surface. Leaving the map ends the
        // march with no hit (sky past the edge, not clamped ground).
        public bool RayTerrain(float ox, float oy, float oz,
            float dx, float dy, float dz, float maxDist, out float hitDist)
        {
            hitDist = maxDist;
            for (var t = 0.5f; t <= maxDist; t += 0.5f)
            {
                var x = (int)(ox + dx * t);
                var z = (int)(oz + dz * t);
                if (!InBounds(x, z))
                    return false;
                if (oy + dy * t <= elevation[z * width + x])
                {
                    hitDist = t;
                    return true;
                }
            }
            return false;
        }

        // Walk only the cells crossed by the burst-to-target segment. Inside
        // a cell the ground is flat, so the lower end of the segment gives
        // the greatest obstruction. Exact corner touches have no thickness.
        public float TerrainObstruction(float x0, float y0, float z0,
            float x1, float y1, float z1, float limit)
        {
            if (Math.Min(y0, y1) >= MaxElevation)
                return 0f;

            var x = (int)Math.Floor(x0);
            var z = (int)Math.Floor(z0);
            var dx = x1 - x0;
            var dz = z1 - z0;
            var stepX = Math.Sign(dx);
            var stepZ = Math.Sign(dz);
            var strideX = stepX == 0 ? float.PositiveInfinity : 1f / Math.Abs(dx);
            var strideZ = stepZ == 0 ? float.PositiveInfinity : 1f / Math.Abs(dz);
            var nextX = stepX == 0 ? strideX : Math.Abs(x + (stepX > 0 ? 1 : 0) - x0) * strideX;
            var nextZ = stepZ == 0 ? strideZ : Math.Abs(z + (stepZ > 0 ? 1 : 0) - z0) * strideZ;
            var enter = 0f;
            var obstruction = 0f;
            while (InBounds(x, z))
            {
                var exit = Math.Min(1f, Math.Min(nextX, nextZ));
                if (exit > enter)
                {
                    var low = y0 + (y1 - y0) * (y1 < y0 ? exit : enter);
                    obstruction = Math.Max(obstruction, elevation[z * width + x] - low);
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

        // Trench: 1m wide, 3m deep along the segment, zig-zagging ~10m
        // legs with alternating 2m offsets where terrain allows (offset
        // skipped when out of bounds or into impassable). Floor depth is
        // measured from the lower side wall, so hulls sitting on the line
        // are excavated rather than raising the floor. Bottom is always
        // basic open ground. openSouth carves a -1m step on the -z side
        // of every cut cell so the trench reads open from the south.
        public void TrenchLine(float x0, float z0, float x1, float z1, bool openSouth = false)
        {
            var dx = x1 - x0;
            var dz = z1 - z0;
            var len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f)
                return;
            var legs = Math.Max(1, (int)Math.Round(len / 10f));
            var px = -dz / len;
            var pz = dx / len;
            var cut = new System.Collections.Generic.HashSet<int>();
            var wx = x0;
            var wz = z0;
            for (var i = 1; i <= legs; i++)
            {
                var t = (float)i / legs;
                var bx = x0 + dx * t;
                var bz = z0 + dz * t;
                var off = 0f;
                if (i < legs)
                    off = (i % 2 == 1) ? 2f : -2f;
                var nx = bx + px * off;
                var nz = bz + pz * off;
                if (off != 0f && (!InBounds((int)nx, (int)nz)
                    || !IsPassable((int)nx, (int)nz)))
                {
                    nx = bx;
                    nz = bz;
                }
                CutTrenchLeg(wx, wz, nx, nz, cut, openSouth);
                wx = nx;
                wz = nz;
            }
        }

        void CutTrenchLeg(float x0, float z0, float x1, float z1,
            System.Collections.Generic.HashSet<int> cut, bool openSouth)
        {
            var dx = x1 - x0;
            var dz = z1 - z0;
            var len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.01f)
                return;
            var px = -dz / len;
            var pz = dx / len;
            var steps = (int)Math.Ceiling(len / 0.5f);
            for (var s = 0; s <= steps; s++)
            {
                var x = (int)(x0 + dx * s / steps);
                var z = (int)(z0 + dz * s / steps);
                if (!IsPassable(x, z))
                    continue;
                if (!cut.Add(z * width + x))
                    continue;
                var ax = (int)(x + 0.5f + px);
                var az = (int)(z + 0.5f + pz);
                var bxx = (int)(x + 0.5f - px);
                var bzz = (int)(z + 0.5f - pz);
                var floor = (float)HeightAt(x, z) - 3f;
                var refs = 0;
                var lowest = float.MaxValue;
                if (InBounds(ax, az) && !cut.Contains(az * width + ax))
                {
                    lowest = HeightAt(ax, az);
                    refs++;
                }
                if (InBounds(bxx, bzz) && !cut.Contains(bzz * width + bxx))
                {
                    var h = HeightAt(bxx, bzz);
                    if (refs == 0 || h < lowest)
                        lowest = h;
                    refs++;
                }
                if (refs > 0)
                    floor = lowest - 3f;
                SetCell(x, z, TerrainType.Open, (short)floor);
                sharpSurface.Add(Index(x, z));
                if (openSouth)
                    OpenSouthStep(x, z);
            }
        }

        // Single -1m step on the -z side of a cut cell: the trench's
        // south edge reads as an open ramp while the north lip stays a
        // full wall. Skips trench cells, low ground, and impassable.
        void OpenSouthStep(int x, int z)
        {
            var nz = z - 1;
            if (!InBounds(x, nz))
                return;
            if (HeightAt(x, nz) <= -1)
                return;
            var t = TerrainAt(x, nz);
            if (!IsPassable(x, nz))
                return;
            SetCell(x, nz, t, -1);
            sharpSurface.Add(Index(x, nz));
        }

        // Wreck: raises a disc to 1m over the local surface. No flag is
        // kept; the hull is ordinary raised ground from here on.
        public void AddHull(float cx, float cz, float radius)
        {
            var top = HeightAt((int)cx, (int)cz) + 1;
            var r = (int)Math.Ceiling(radius);
            for (var z = (int)cz - r; z <= (int)cz + r; z++)
            {
                for (var x = (int)cx - r; x <= (int)cx + r; x++)
                {
                    if (!InBounds(x, z))
                        continue;
                    var ddx = (x + 0.5f) - cx;
                    var ddz = (z + 0.5f) - cz;
                    if (ddx * ddx + ddz * ddz > radius * radius)
                        continue;
                    var i = z * width + x;
                    if (elevation[i] < top)
                    {
                        elevation[i] = (short)top;
                        if (top > maxElevation)
                            maxElevation = top;
                    }
                }
            }
        }

    }
}
