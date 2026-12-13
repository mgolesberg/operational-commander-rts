using System;
using Sim.Content;
using Sim.Core;

namespace OCP
{
    public sealed class SimTerrainQueries : ITerrainQueries, IShotOcclusion, IExplosionTerrain
    {
        const int CellCm = 100;
        readonly Simulation world;
        readonly ITerrainQueries authored;
        public SimTerrainShotOcclusion Rays { get; }
        public int Width { get; }
        public int Height { get; }
        internal bool HasAuthoredPaint => authored != null;
        internal bool CanCheckpoint(Simulation owner) =>
            ReferenceEquals(world, owner) && world.BaseTerrain != null &&
            (authored == null || (authored.Width == Width && authored.Height == Height));
        public int MaxElevation => (int)Math.Ceiling(MaximumElevationM);
        public float MaximumElevationM => Rays.MaximumElevationM;

        public SimTerrainQueries(Simulation world, int width, int height, ITerrainQueries authored = null)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.authored = authored;
            if (width <= 0 || height <= 0 || width > world.WidthCm / CellCm || height > world.HeightCm / CellCm)
                throw new ArgumentException("Playable bounds must fit the Sim world.");
            Width = width;
            Height = height;
            Rays = new SimTerrainShotOcclusion(world);
        }

        public static Heightfield FlatHeightfield(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("Playable dimensions must be positive.");
            const int tileMeters = Heightfield.TileCm / CellCm;
            int tilesX = (width - 1) / tileMeters + 1;
            int tilesY = (height - 1) / tileMeters + 1;
            int samplesX = tilesX * Heightfield.SamplesPerTile + 1;
            int samplesY = tilesY * Heightfield.SamplesPerTile + 1;
            return new Heightfield(tilesX, tilesY, new short[checked(samplesX * samplesY)]);
        }

        public static Simulation CreateFlatTerrainWorld(int width, int height, ulong seed) =>
            CreateFlatTerrainWorld(width, height, seed, 1, null);

        public static Simulation CreateFlatTerrainWorld(int width, int height, ulong seed,
            int capacity, UnitType[] types)
        {
            var field = FlatHeightfield(width, height);
            return new Simulation(capacity, field.WidthCm, field.HeightCm, seed,
                types ?? new[] { new UnitType(1, 1, 1, 1) }, field);
        }

        public static Heightfield SampleHeightfield(ITerrainQueries source)
        {
            const int tileMeters = Heightfield.TileCm / CellCm;
            const int spacing = Heightfield.SampleCm / CellCm;
            int tilesX = (source.Width - 1) / tileMeters + 1;
            int tilesY = (source.Height - 1) / tileMeters + 1;
            int columns = tilesX * Heightfield.SamplesPerTile + 1;
            int rows = tilesY * Heightfield.SamplesPerTile + 1;
            var heights = new short[checked(columns * rows)];
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
                heights[row * columns + column] = checked((short)(10 * source.HeightAt(
                    Math.Min(column * spacing, source.Width - 1), Math.Min(row * spacing, source.Height - 1))));
            return new Heightfield(tilesX, tilesY, heights);
        }

        public bool InBounds(int x, int z) => (uint)x < (uint)Width && (uint)z < (uint)Height;
        SurfaceSample Cell(int x, int z) => world.GetSurface(x * CellCm + 50, z * CellCm + 50);
        public short HeightAt(int x, int z) => InBounds(x, z)
            ? (short)Math.Clamp(Math.Round(Cell(x, z).ElevationCm / 100d), short.MinValue, short.MaxValue) : (short)0;
        public bool IsPassable(int x, int z) => InBounds(x, z) &&
            (authored?.IsPassable(x, z) ?? true) && (Cell(x, z).Flags & SurfaceFlags.BlocksMovement) == 0;
        public TerrainType TerrainAt(int x, int z) => InBounds(x, z) && (Cell(x, z).Flags & SurfaceFlags.BlocksMovement) == 0
            ? authored?.TerrainAt(x, z) ?? TerrainType.Open : TerrainType.Impassable;
        public VegLevel VegAt(int x, int z) => authored?.VegAt(x, z) ?? VegLevel.None;
        public bool IsRough(int x, int z) => authored?.IsRough(x, z) ?? false;
        public bool HasTracks(int x, int z) => authored?.HasTracks(x, z) ?? false;
        public bool HasSharpSurface(int x, int z) => authored?.HasSharpSurface(x, z) ?? false;
        public int SpeedProfileAt(int x, int z) => InBounds(x, z) && (Cell(x, z).Flags & SurfaceFlags.BlocksMovement) == 0
            ? authored?.SpeedProfileAt(x, z) ?? 0 : MapData.ImpassableProfile;
        public float MoveCostAt(int x, int z) => IsPassable(x, z)
            ? authored?.MoveCostAt(x, z) ?? MapData.MoveCost(TerrainType.Open) : MapData.MoveCost(TerrainType.Impassable);

        public TerrainProfile ProfileAtCm(int x, int z)
        {
            if ((uint)x >= (uint)(Width * CellCm) || (uint)z >= (uint)(Height * CellCm) ||
                (world.GetSurface(x, z).Flags & SurfaceFlags.BlocksMovement) != 0)
                return new TerrainProfile(GroundKind.Impassable);
            int index = authored?.SpeedProfileAt(x / CellCm, z / CellCm) ?? 0;
            if (index >= 28)
                return new TerrainProfile((GroundKind)(index - 25));
            var ground = (GroundKind)(index / 12);
            var vegetation = (Vegetation)(index % 12 / 4);
            return new TerrainProfile(ground, vegetation, (index & 2) != 0, (index & 1) != 0);
        }

        public bool CanTraverse(float fromX, float fromZ, float toX, float toZ) =>
            InBounds((int)Math.Floor(fromX), (int)Math.Floor(fromZ)) &&
            InBounds((int)Math.Floor(toX), (int)Math.Floor(toZ)) &&
            (authored?.CanTraverse(fromX, fromZ, toX, toZ) ?? true) &&
            world.CanNavigateBetween(Cm(fromX), Cm(fromZ), Cm(toX), Cm(toZ));

        internal bool CanTraverseCm(int fromX, int fromZ, int toX, int toZ) =>
            (authored?.CanTraverse(fromX / 100f, fromZ / 100f, toX / 100f, toZ / 100f) ?? true) &&
            world.CanNavigateBetween(fromX, fromZ, toX, toZ);

        public float FirstBlocker(DirectShot shot, float limit) =>
            FirstTerrainContact(shot.ox, shot.oy, shot.oz, shot.dx, shot.dy, shot.dz, limit);

        public float FirstTerrainContact(float ox, float oy, float oz, float dx, float dy, float dz, float limit) =>
            Rays.FirstTerrainContact(ox, oy, oz, dx, dy, dz, limit, Width, Height);

        public bool RayTerrain(float ox, float oy, float oz, float dx, float dy, float dz, float maxDist, out float hitDist)
        {
            hitDist = FirstTerrainContact(ox, oy, oz, dx, dy, dz, maxDist);
            if (!float.IsPositiveInfinity(hitDist)) return true;
            hitDist = maxDist;
            return false;
        }

        public float TerrainObstruction(float x0, float y0, float z0, float x1, float y1, float z1, float limit) =>
            Rays.TerrainObstruction(x0, y0, z0, x1, y1, z1, limit);

        public void AddHull(float cx, float cz, float radius)
        {
            if (radius <= 0f || !InBounds((int)Math.Floor(cx), (int)Math.Floor(cz))) return;
            int left = Math.Max(0, (int)Math.Floor(cx - radius - 1f)) * CellCm;
            int bottom = Math.Max(0, (int)Math.Floor(cz - radius - 1f)) * CellCm;
            int right = Math.Min(Width, (int)Math.Ceiling(cx + radius + 1f)) * CellCm;
            int top = Math.Min(Height, (int)Math.Ceiling(cz + radius + 1f)) * CellCm;
            int columns = (right - left) / CellCm + 1;
            int rows = (top - bottom) / CellCm + 1;
            var heights = new int[columns * rows];
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                int x = left + column * CellCm, z = bottom + row * CellCm;
                bool interior = column > 0 && column < columns - 1 && row > 0 && row < rows - 1;
                double dx = x / 100d - cx, dz = z / 100d - cz;
                heights[row * columns + column] = world.BaseTerrain.BoundaryElevationCm(x, z) +
                    (interior && dx * dx + dz * dz <= Math.Max(radius * radius, 0.5f) ? CellCm : 0);
            }
            uint id = checked(world.TerrainRevision + 1);
            while (world.TryGetTerrainFeature(id, out _)) id = checked(id + 1);
            var hull = new SurfacePatch(id, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision,
                left, bottom, right, top, CellCm, heights);
            if (world.TryConstructTerrain(new[] { hull }))
                world.PublishNavigation(world.TerrainRevision);
        }

        private static int Cm(float meters) => checked((int)Math.Floor(meters * 100d));
    }
}
