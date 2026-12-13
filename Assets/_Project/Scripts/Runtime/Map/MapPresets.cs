using Sim.Content;
using Sim.Core;

namespace OCP
{
    // Demo map shared by the scene builder (editor) and the test driver
    // (runtime): both run the same paint, so no 75MB array is serialized.
    public static class MapPresets
    {
        public const float ExplosiveCoverBurstX = 212.5f;
        public const float ExplosiveCoverTargetX = 232.5f;
        public const float SpeedLaneStartX = 20.5f;
        public const float SpeedLaneEndX = 80.5f;

        public static float SpeedLaneZ(int lane)
        {
            return lane == 0 ? 100.5f : 120.5f;
        }

        public static float ExplosiveCoverBurstXForLane(int lane)
        {
            return lane < 3 ? ExplosiveCoverBurstX + ExplosiveCoverLaneOffsetX(lane) : 227.5f;
        }

        public static float ExplosiveCoverLaneZ(int lane)
        {
            return 60.5f + lane * 55f;
        }

        public static float ExplosiveCoverLaneOffsetX(int lane)
        {
            return lane == 1 ? 8f : 0f; // Stand on solid ground alongside the trench.
        }

        public static MapData CreateExplosiveCoverDemo()
        {
            var map = new MapData(400, 400);
            for (var lane = 0; lane < 3; lane++)
            {
                var z = (int)ExplosiveCoverLaneZ(lane);
                map.FillRect(230, z - 5, 234, z + 5, TerrainType.Open, -3);
                map.MarkSharpSurface(230, z - 5, 234, z + 5);
            }
            var shelfZ = (int)ExplosiveCoverLaneZ(2);
            map.FillRect(232, shelfZ - 1, 233, shelfZ + 1, TerrainType.Open, -2);
            map.MarkSharpSurface(232, shelfZ - 1, 233, shelfZ + 1);
            // The fifth and sixth lanes have 1 m and 2 m revetments.
            map.FillRect(229, 275, 229, 285, TerrainType.Open, 1);
            map.FillRect(229, 329, 229, 341, TerrainType.Open, 2);
            return map;
        }

        // Orders proving ground: flat maneuver room plus a central hill
        // tall enough to trigger crest debuffs (6m prominence).
        public static void PaintOrders(MapData map)
        {
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            map.FillCircle(200, 200, 35, TerrainType.Open, 8);
            map.FillCircle(90, 320, 25, TerrainType.Open, 0);
            map.OverlayCircle(90, 320, 25, false, VegLevel.Light);
            map.FillCircle(320, 90, 20, TerrainType.Open, 1);
            map.OverlayCircle(320, 90, 20, true, VegLevel.None);
        }

        // Left, bottom, right, top (inclusive), height in meters.
        static readonly int[,] MortarRangeFeatures =
        {
            { 181, 153, 188, 162, -2 },
            { 181, 237, 188, 246, -2 },
            { 320, 150, 322, 168, 2 },
            { 320, 233, 322, 251, 3 }
        };

        public static Simulation CreateSimMortarRange(int size, uint seed, int capacity = 1, UnitType[] types = null)
        {
            const int spacing = 25;
            var world = SimTerrainQueries.CreateFlatTerrainWorld(size, size, seed, capacity, types);
            var patches = new SurfacePatch[MortarRangeFeatures.GetLength(0)];
            for (int i = 0; i < patches.Length; i++)
            {
                int left = MortarRangeFeatures[i, 0] * 100, bottom = MortarRangeFeatures[i, 1] * 100;
                int right = (MortarRangeFeatures[i, 2] + 1) * 100, top = (MortarRangeFeatures[i, 3] + 1) * 100;
                int columns = (right - left) / spacing + 1, rows = (top - bottom) / spacing + 1;
                var heights = new int[columns * rows];
                int height = MortarRangeFeatures[i, 4] * 100;
                for (int row = 1; row < rows - 1; row++)
                for (int column = 1; column < columns - 1; column++)
                    heights[row * columns + column] = height;
                patches[i] = new SurfacePatch((uint)i + 1, height < 0 ? FeatureKind.Trench : FeatureKind.Revetment,
                    0, 0, SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision, left, bottom, right, top, spacing, heights);
            }
            if (!world.TryConstructTerrain(patches))
                throw new System.InvalidOperationException("Could not construct the Mortar Range terrain.");
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }

        public static Simulation CreateSimTrenchRatWithPaint(int size, uint seed, out MapData paint) =>
            CreateSimTrenchRat(size, seed, 1, out paint);

        public static Simulation CreateSimTrenchRat(int size, uint seed, int capacity = 1, UnitType[] types = null) =>
            CreateSimTrenchRat(size, seed, capacity, out _, types);

        internal static Simulation CreateSimTrenchRat(int size, uint seed, int capacity, out MapData authored,
            UnitType[] types = null)
        {
            authored = new MapData(size, size);
            authored.TrenchLine(250f, 300f, 450f, 300f, true);
            var world = SimTerrainQueries.CreateFlatTerrainWorld(size, size, seed, capacity, types);
            const int left = 24800, bottom = 29400, right = 45200, top = 30600, spacing = 25;
            const int columns = (right - left) / spacing + 1, rows = (top - bottom) / spacing + 1;
            var heights = new int[columns * rows];
            for (int row = 1; row < rows - 1; row++)
            for (int column = 1; column < columns - 1; column++)
                heights[row * columns + column] =
                    authored.HeightAt((left + column * spacing) / 100, (bottom + row * spacing) / 100) * 100;
            var trench = new SurfacePatch(1, FeatureKind.Trench, 0, 0,
                SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision, left, bottom, right, top, spacing, heights);
            if (!world.TryConstructTerrain(new[] { trench }))
                throw new System.InvalidOperationException("Could not construct the Trench Rat terrain.");
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }

        // Sim-native large-map worlds: base heights sampled from the
        // LargeMapPresets paint at the Sim 5 m lattice, with no authored
        // fallback. All cells stay passable (neither map paints impassable
        // ground; Gettysburg streams are passable shallow water), and
        // movement profiles read uniform full-speed until Sim carries
        // per-cell profiles -- road, rough, vegetation, and water costs and
        // tints currently resolve as open ground.
        public static Simulation CreateSimCrucible(int size, uint seed)
        {
            return CreateSimCrucible(size, seed, 1, null);
        }

        public static Simulation CreateSimCrucible(int size, uint seed, int capacity, UnitType[] types)
        {
            var source = LargeMapPresets.CreateCrucible();
            return SampleHeightfieldWorld(source, size, seed, capacity, types);
        }

        public static Simulation CreateSimGettysburg(int size, uint seed)
        {
            return CreateSimGettysburg(size, seed, 1, null);
        }

        public static Simulation CreateSimGettysburg(int size, uint seed, int capacity, UnitType[] types)
        {
            var source = LargeMapPresets.CreateGettysburg();
            return SampleHeightfieldWorld(source, size, seed, capacity, types);
        }

        public static Simulation SampleHeightfieldWorld(MapData source, int size, uint seed) =>
            SampleHeightfieldWorld(source, size, seed, 1, null);

        internal static Simulation SampleHeightfieldWorld(MapData source, int size, uint seed, int capacity, UnitType[] types)
        {
            if (size != source.Width || size != source.Height)
                throw new System.ArgumentException("Sim worlds must match the paint size.");
            var field = SimTerrainQueries.SampleHeightfield(source);
            var world = new Simulation(capacity, field.WidthCm, field.HeightCm, seed,
                types ?? new[] { new UnitType(1, 1, 1, 1) }, field);
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }

        // Sim-native orders proving ground: heights sampled from the orders
        // paint at the Sim 5 m lattice, with no authored fallback. The hill,
        // rough, and vegetation speed variation reads as open until Sim
        // carries per-cell profiles.
        public static Simulation CreateSimOrdersDemo(int size, uint seed)
        {
            return CreateSimOrdersDemo(size, seed, 1, null);
        }

        public static Simulation CreateSimOrdersDemo(int size, uint seed, int capacity, UnitType[] types)
        {
            var source = new MapData(size, size);
            PaintOrders(source);
            return SampleHeightfieldWorld(source, size, seed, capacity, types);
        }

        public static void PaintDemo(MapData map)
        {
            map.FillRect(0, 0, 199, 199, TerrainType.Open, 0);
            map.FillCircle(50, 50, 25, TerrainType.Open, 0);
            map.OverlayCircle(50, 50, 25, false, VegLevel.Light);
            map.FillCircle(140, 60, 30, TerrainType.Open, 1);
            map.OverlayCircle(140, 60, 30, true, VegLevel.None);
            map.FillRect(150, 150, 199, 199, TerrainType.Impassable, 0);
            map.FillRect(0, 150, 60, 199, TerrainType.Open, 4); // plateau
            for (var i = 0; i < 4; i++) // stepped ramp up to it
                map.FillRect(61 + i * 5, 150, 65 + i * 5, 199, TerrainType.Open, (short)(3 - i));
            map.FillRect(0, 90, 99, 139, TerrainType.Impassable, 0);
            map.FillRect(10, 100, 89, 109, TerrainType.Road, 0);
            map.FillRect(10, 120, 89, 129, TerrainType.Rough, 0);
        }
    }
}
