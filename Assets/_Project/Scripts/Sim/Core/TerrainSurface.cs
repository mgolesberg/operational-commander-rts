using System;
using System.Collections.Generic;
using System.IO;

namespace Sim.Core
{
    [Flags]
    public enum SurfaceFlags : uint { None = 0, BlocksMovement = 1, BlocksVision = 2, BlocksRays = 4 }

    public enum FeatureKind : ushort { Trench, Ditch, Obstacle, Revetment, Berm }

    public readonly struct SurfaceSample
    {
        public readonly uint SurfaceId;
        public readonly int ElevationCm;
        public readonly ushort Material;
        public readonly SurfaceFlags Flags;

        internal SurfaceSample(uint surfaceId, int elevationCm, ushort material, SurfaceFlags flags)
        {
            SurfaceId = surfaceId;
            ElevationCm = elevationCm;
            Material = material;
            Flags = flags;
        }
    }

    public sealed class SurfacePatch
    {
        private int[] samples;
        private List<int> packedGeometry;
        public uint Revision { get; private set; }
        public int GeometryOffset { get; private set; }
        public int GeometryCount { get; }
        public int MaximumElevationCm { get; }
        private readonly int stride, spacing;

        public uint Id { get; }
        public FeatureKind Kind { get; }
        public ushort Material { get; }
        public byte Owner { get; }
        public SurfaceFlags Flags { get; }
        public int Left { get; }
        public int Bottom { get; }
        public int Right { get; }
        public int Top { get; }

        public SurfacePatch(uint id, FeatureKind kind, ushort material, byte owner, SurfaceFlags flags,
            int left, int bottom, int right, int top, int spacingCm, ReadOnlySpan<int> elevationCm)
        {
            if (id == 0 || left < 0 || bottom < 0 || right <= left || top <= bottom ||
                spacingCm <= 0 || Heightfield.SampleCm % spacingCm != 0 ||
                left % spacingCm != 0 || bottom % spacingCm != 0 ||
                right % spacingCm != 0 || top % spacingCm != 0)
                throw new ArgumentException("Patch bounds must align to a positive spacing that divides the base spacing.");

            Id = id;
            Kind = kind;
            Material = material;
            Owner = owner;
            Flags = flags;
            Left = left;
            Bottom = bottom;
            Right = right;
            Top = top;
            spacing = spacingCm;
            stride = checked((right - left) / spacing + 1);
            int rows = checked((top - bottom) / spacing + 1);
            if (elevationCm.Length != checked(stride * rows))
                throw new ArgumentException("Each patch vertex must have an elevation.", nameof(elevationCm));
            samples = elevationCm.ToArray();
            GeometryCount = samples.Length;
            int max = int.MinValue;
            foreach (int sample in samples) if (sample > max) max = sample;
            MaximumElevationCm = max;
        }

        internal SurfacePatch Pack(List<int> geometry, uint revision)
        {
            var committed = (SurfacePatch)MemberwiseClone();
            committed.Revision = revision;
            committed.packedGeometry = geometry;
            committed.GeometryOffset = geometry.Count;
            for (int i = 0; i < GeometryCount; i++) geometry.Add(HeightAt(i));
            committed.samples = null;
            return committed;
        }

        public int SampleSpacingCm => spacing;

        public int VertexElevationCm(int column, int row)
        {
            if ((uint)column >= (uint)stride || (uint)row >= (uint)(GeometryCount / stride))
                throw new ArgumentOutOfRangeException("Vertex lies outside the feature lattice.");
            return HeightAt(row * stride + column);
        }

        private int HeightAt(int index) => packedGeometry == null ? samples[index] : packedGeometry[GeometryOffset + index];

        public void WritePlacement(BinaryWriter writer)
        {
            writer.Write(Id);
            writer.Write(Revision);
            writer.Write((ushort)Kind);
            writer.Write(Material);
            writer.Write(Owner);
            writer.Write((uint)Flags);
            writer.Write(Left);
            writer.Write(Bottom);
            writer.Write(Right);
            writer.Write(Top);
            writer.Write(spacing);
            writer.Write(GeometryCount);
            for (int i = 0; i < GeometryCount; i++) writer.Write(HeightAt(i));
        }

        internal static SurfacePatch ReadState(BinaryReader reader)
        {
            uint id = reader.ReadUInt32();
            uint revision = reader.ReadUInt32();
            var kind = (FeatureKind)reader.ReadUInt16();
            ushort material = reader.ReadUInt16();
            byte owner = reader.ReadByte();
            var flags = (SurfaceFlags)reader.ReadUInt32();
            int left = reader.ReadInt32();
            int bottom = reader.ReadInt32();
            int right = reader.ReadInt32();
            int top = reader.ReadInt32();
            int spacing = reader.ReadInt32();
            int count = reader.ReadInt32();
            if (left < 0 || bottom < 0 || right <= left || top <= bottom || spacing <= 0 ||
                count != ((long)(right - left) / spacing + 1) * ((long)(top - bottom) / spacing + 1) ||
                (reader.BaseStream.CanSeek && count > (reader.BaseStream.Length - reader.BaseStream.Position) / 4))
                throw new InvalidDataException("Invalid checkpoint patch bounds or sample count.");
            var elevation = new int[count];
            for (int i = 0; i < count; i++) elevation[i] = reader.ReadInt32();
            return new SurfacePatch(id, kind, material, owner, flags, left, bottom, right, top, spacing, elevation)
            {
                Revision = revision
            };
        }

        internal bool Overlaps(SurfacePatch patch) =>
            Left < patch.Right && patch.Left < Right && Bottom < patch.Top && patch.Bottom < Top;

        internal SurfaceSample Sample(int x, int y)
        {
            int dx = (x - Left) % spacing;
            int dy = (y - Bottom) % spacing;
            int index = (y - Bottom) / spacing * stride + (x - Left) / spacing;
            long weighted = (long)HeightAt(index) * (spacing - Math.Max(dx, dy))
                + (long)HeightAt(index + stride + 1) * Math.Min(dx, dy);
            if (dx >= dy) weighted += (long)HeightAt(index + 1) * (dx - dy);
            else weighted += (long)HeightAt(index + stride) * (dy - dx);
            return new SurfaceSample(Id, (int)(weighted / spacing), Material, Flags);
        }

        internal bool MatchesBoundary(Heightfield field)
        {
            int rows = GeometryCount / stride;
            for (int x = 0; x < stride; x++)
            {
                int worldX = Left + x * spacing;
                if (HeightAt(x) != field.BoundaryElevationCm(worldX, Bottom) ||
                    HeightAt((rows - 1) * stride + x) != field.BoundaryElevationCm(worldX, Top)) return false;
            }
            for (int y = 1; y < rows - 1; y++)
            {
                int worldY = Bottom + y * spacing;
                if (HeightAt(y * stride) != field.BoundaryElevationCm(Left, worldY) ||
                    HeightAt(y * stride + stride - 1) != field.BoundaryElevationCm(Right, worldY)) return false;
            }
            return true;
        }
    }

    public sealed class TerrainSurface
    {
        private readonly Heightfield ground;
        private readonly List<SurfacePatch> patches = new List<SurfacePatch>();
        private readonly Dictionary<(int X, int Y), uint> regionRevisions = new Dictionary<(int, int), uint>();
        private readonly Dictionary<(int X, int Y), uint> tileRevisions = new Dictionary<(int, int), uint>();
        private readonly List<int> geometry = new List<int>();
        private readonly Dictionary<uint, SurfacePatch> byId = new Dictionary<uint, SurfacePatch>();
        private readonly SpatialIndex featureIndex = new SpatialIndex();
        private readonly List<uint> candidates = new List<uint>();
        private BoxOcclusion movementBlockers = new BoxOcclusion(ReadOnlySpan<Occluder>.Empty);

        public uint Revision { get; private set; }
        public int MaximumElevationCm { get; private set; }
        public uint NavigationRevision { get; private set; }
        public bool NavigationReady => NavigationRevision == Revision;

        public TerrainSurface(Heightfield ground)
        {
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
            MaximumElevationCm = ground.MaximumElevationCm;
        }

        public SurfaceSample Query(int x, int y)
        {
            featureIndex.Query(new BoundsCm(x, y, x, y), candidates);
            if (candidates.Count > 0) return byId[candidates[0]].Sample(x, y);
            return new SurfaceSample(0, ground.ElevationCm(x, y), 0, SurfaceFlags.None);
        }

        // The tick owner submits a complete batch. Any failed placement leaves the world unchanged.
        public bool TryConstruct(ReadOnlySpan<SurfacePatch> batch)
        {
            for (int i = 0; i < batch.Length; i++)
            {
                SurfacePatch patch = batch[i];
                if (patch == null || patch.Right > ground.WidthCm || patch.Top > ground.HeightCm ||
                    byId.ContainsKey(patch.Id) || !patch.MatchesBoundary(ground)) return false;
                featureIndex.Query(PatchBounds(patch), candidates);
                if (candidates.Count != 0) return false;
                for (int j = 0; j < i; j++)
                    if (batch[j].Id == patch.Id || batch[j].Overlaps(patch)) return false;
            }
            if (batch.IsEmpty) return true;

            uint nextRevision = checked(Revision + 1);
            SurfacePatch[] ordered = batch.ToArray();
            Array.Sort(ordered, (a, b) => a.Id.CompareTo(b.Id));
            foreach (SurfacePatch patch in ordered)
            {
                SurfacePatch committed = patch.Pack(geometry, nextRevision);
                patches.Add(committed);
                MaximumElevationCm = Math.Max(MaximumElevationCm, committed.MaximumElevationCm);
                byId.Add(committed.Id, committed);
                featureIndex.Upsert(committed.Id, PatchBounds(committed));
                MarkPatchRegions(committed, tileRevisions, 0);
                MarkPatchRegions(committed, regionRevisions, FlowField.CellCm / 2);
            }
            RefreshMovementBlockers();
            Revision = nextRevision;
            return true;
        }

        public uint RegionRevision(int x, int y) =>
            regionRevisions.TryGetValue((x, y), out uint revision) ? revision : 0;

        public bool IsRegionReady(int x, int y) => RegionRevision(x, y) <= NavigationRevision;

        public uint TileRevision(int x, int y) =>
            tileRevisions.TryGetValue((x, y), out uint revision) ? revision : 0;

        // Navigation uses a half-cell halo to invalidate both ends of affected edges.
        private void MarkPatchRegions(SurfacePatch patch, Dictionary<(int X, int Y), uint> revisions, int halo)
        {
            int x0 = SimMath.FloorDivide(patch.Left - halo, Heightfield.TileCm);
            int y0 = SimMath.FloorDivide(patch.Bottom - halo, Heightfield.TileCm);
            int x1 = (int)(((long)patch.Right + halo - (halo == 0 ? 1 : 0)) / Heightfield.TileCm);
            int y1 = (int)(((long)patch.Top + halo - (halo == 0 ? 1 : 0)) / Heightfield.TileCm);
            for (int y = Math.Max(0, y0); y <= Math.Min(ground.TilesY - 1, y1); y++)
            for (int x = Math.Max(0, x0); x <= Math.Min(ground.TilesX - 1, x1); x++)
                revisions[(x, y)] = patch.Revision;
        }

        internal void WriteState(BinaryWriter writer)
        {
            writer.Write(ground.ContentHash.ToArray());
            writer.Write(Revision);
            writer.Write(NavigationRevision);
            writer.Write(patches.Count);
            foreach (SurfacePatch patch in patches) patch.WritePlacement(writer);
        }

        private static BoundsCm PatchBounds(SurfacePatch patch) =>
            new BoundsCm(patch.Left, patch.Bottom, patch.Right - 1, patch.Top - 1);

        public Heightfield BaseTerrain => ground;

        public void ReadFeatures(BoundsCm bounds, List<SurfacePatch> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            featureIndex.Query(bounds, candidates);
            output.Clear();
            foreach (uint id in candidates) output.Add(byId[id]);
        }

        public bool TryGetFeature(uint id, out SurfacePatch patch) => byId.TryGetValue(id, out patch);

        internal bool CanTraverse(int fromX, int fromY, int toX, int toY) =>
            movementBlockers.FirstBlocker(new PointCm(fromX, fromY, 0),
                new PointCm(toX, toY, 0), SurfaceFlags.BlocksMovement) == 0;

        private void RefreshMovementBlockers()
        {
            var blockers = new List<Occluder>();
            foreach (SurfacePatch patch in patches)
            {
                if (patch.Revision <= NavigationRevision && (patch.Flags & SurfaceFlags.BlocksMovement) == 0)
                    continue;
                blockers.Add(new Occluder(patch.Id, new PointCm(patch.Left, patch.Bottom, 0),
                    new PointCm(patch.Right, patch.Top, 0), SurfaceFlags.BlocksMovement));
            }
            movementBlockers = new BoxOcclusion(blockers.ToArray());
        }

        internal void ReadState(BinaryReader reader)
        {
            byte[] hash = reader.ReadBytes(32);
            if (!ground.ContentHash.SequenceEqual(hash)) throw new InvalidDataException("Incorrect base heightfield.");
            uint revision = reader.ReadUInt32();
            uint navigation = reader.ReadUInt32();
            int count = reader.ReadInt32();
            if (navigation > revision || count < 0 || revision > count ||
                (reader.BaseStream.CanSeek && count > (reader.BaseStream.Length - reader.BaseStream.Position) / 36))
                throw new InvalidDataException("Invalid checkpoint terrain revision or feature count.");
            var batch = new SurfacePatch[count];
            for (int i = 0; i < count; i++) batch[i] = SurfacePatch.ReadState(reader);
            for (int first = 0; first < count;)
            {
                uint featureRevision = batch[first].Revision;
                int end = first + 1;
                while (end < count && batch[end].Revision == featureRevision) end++;
                if (featureRevision != Revision + 1 || !TryConstruct(batch.AsSpan(first, end - first)))
                    throw new InvalidDataException("Invalid checkpoint construction geometry.");
                first = end;
            }
            if (Revision != revision) throw new InvalidDataException("Missing terrain revisions.");
            NavigationRevision = navigation;
            RefreshMovementBlockers();
        }

        public bool PublishNavigation(uint builtRevision)
        {
            if (builtRevision != Revision) return false;
            if (NavigationRevision != builtRevision)
            {
                NavigationRevision = builtRevision;
                RefreshMovementBlockers();
            }
            return true;
        }
    }
}
