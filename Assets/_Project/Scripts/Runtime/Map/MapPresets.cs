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

        public static CompositeTerrain CreateExplosivesDemo()
        {
            var map = new CompositeTerrain(400, 400);
            for (var z = 140; z <= 220; z += 80)
            {
                map.FillRect(188, z, 195, z, TerrainType.Open, -1);
                map.FillRect(196, z, 199, z, TerrainType.Open, -2);
                map.FillRect(200, z, 212, z, TerrainType.Open, -3);
                map.MarkSharpSurface(188, z, 212, z);
            }
            map.FillRect(197, 354, 197, 366, TerrainType.Open, 1);
            return map;
        }

        public static CompositeTerrain CreateExplosiveCoverDemo()
        {
            var map = new CompositeTerrain(400, 400);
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
        public static void PaintOrders(CompositeTerrain map)
        {
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            map.FillCircle(200, 200, 35, TerrainType.Open, 8);
            map.FillCircle(90, 320, 25, TerrainType.Open, 0);
            map.OverlayCircle(90, 320, 25, false, VegLevel.Light);
            map.FillCircle(320, 90, 20, TerrainType.Open, 1);
            map.OverlayCircle(320, 90, 20, true, VegLevel.None);
        }

        public static void PaintMortarRange(CompositeTerrain map)
        {
            // Open targets at 82m, trenches at 166m, revetments at 304m.
            map.FillRect(181, 153, 188, 162, TerrainType.Open, -2);
            map.FillRect(181, 237, 188, 246, TerrainType.Open, -2);
            map.MarkSharpSurface(181, 153, 188, 162);
            map.MarkSharpSurface(181, 237, 188, 246);
            map.FillRect(320, 150, 322, 168, TerrainType.Open, 2);
            map.FillRect(320, 233, 322, 251, TerrainType.Open, 3);
        }

        public static void PaintDemo(CompositeTerrain map)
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
