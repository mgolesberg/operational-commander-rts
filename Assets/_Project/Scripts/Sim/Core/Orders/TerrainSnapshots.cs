using System;
using System.Collections.Generic;
using Sim.Core;

namespace OCP
{
    // Read-only presentation boundary. Each sample is a value at the current
    // Sim revision. Authored paint supplies material tags only.
    public sealed class TerrainSnapshots
    {
        readonly Simulation world;
        readonly MapData paint;

        public int Width { get; }
        public int Height { get; }
        public uint Revision => world.TerrainRevision;

        public TerrainSnapshots(Simulation world, int width, int height, MapData paint = null)
        {
            if (world?.BaseTerrain == null || width <= 0 || height <= 0 ||
                width > world.WidthCm / 100 || height > world.HeightCm / 100 ||
                (paint != null && (paint.Width != width || paint.Height != height)))
                throw new ArgumentException("Terrain snapshots require a matching Sim surface.");
            Rays = new SimTerrainShotOcclusion(world);
            this.world = world;
            this.paint = paint;
            Width = width;
            Height = height;
        }

        public SimTerrainShotOcclusion Rays { get; }

        public bool InBounds(int x, int z) => (uint)x < (uint)Width && (uint)z < (uint)Height;

        public void ReadFeatures(BoundsCm bounds, List<SurfacePatch> features) =>
            world.ReadTerrainFeatures(bounds, features);

        public Cell Read(int x, int z)
        {
            if (!InBounds(x, z))
                return default;
            var surface = world.GetSurface(x * 100 + 50, z * 100 + 50);
            var ground = (surface.Flags & SurfaceFlags.BlocksMovement) != 0
                ? TerrainType.Impassable : paint?.TerrainAt(x, z) ?? TerrainType.Open;
            float elevation = surface.ElevationCm * 0.01f;
            return new Cell(elevation, ground, paint?.VegAt(x, z) ?? VegLevel.None,
                paint?.IsRough(x, z) ?? false, paint?.HasTracks(x, z) ?? false,
                paint?.HasSharpSurface(x, z) ?? false);
        }

        public readonly struct Cell
        {
            public readonly float Elevation;
            public readonly TerrainType Ground;
            public readonly VegLevel Vegetation;
            public readonly bool Rough, Tracks, Sharp;

            public Cell(float elevation, TerrainType ground, VegLevel vegetation, bool rough, bool tracks, bool sharp)
            {
                Elevation = elevation;
                Ground = ground;
                Vegetation = vegetation;
                Rough = rough;
                Tracks = tracks;
                Sharp = sharp;
            }
        }
    }
}
