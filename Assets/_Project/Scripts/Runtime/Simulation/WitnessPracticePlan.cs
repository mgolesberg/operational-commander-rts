using System;
using Sim.Core;

namespace OCP
{
    // Shared by the scene builder, live match, and seeded rehearsal.
    public static class WitnessPracticePlan
    {
        public const int SharkCount = 4;
        public const int InfantryCount = 6;
        public const float SharkZ = 4600f;
        public const float SharkAltitude = 30f;
        public const float TrenchCenterZ = 4808.5f;
        const float TrenchHalfWidth = 1f;

        public static float LaneX(int lane) => 5600.5f + lane * 8f;
        public static float InfantryZ(int lane) => TrenchCenterZ + (lane < SharkCount ? -0.25f : 0.25f);

        public static Simulation BuildWorld(AuthoredMap document, uint seed, int capacity, out MapData paint)
        {
            var world = LargeMapPresets.BuildAuthored(document, seed, capacity, out paint);
            const int left = 559600, right = 564500, spacing = 50;
            const int bottom = (int)((TrenchCenterZ - TrenchHalfWidth) * 100);
            const int top = (int)((TrenchCenterZ + TrenchHalfWidth) * 100);
            const int columns = (right - left) / spacing + 1;
            var heights = new int[columns * ((top - bottom) / spacing + 1)];
            for (int z = bottom; z <= top; z += spacing)
            for (int x = left; x <= right; x += spacing)
            {
                int baseline = world.GetSurface(x, z).ElevationCm;
                bool floor = x > left && x < right && z > bottom && z < top;
                heights[(z - bottom) / spacing * columns + (x - left) / spacing] = baseline - (floor ? 300 : 0);
            }
            var trench = new SurfacePatch(uint.MaxValue, FeatureKind.Trench, 0, 0,
                SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision,
                left, bottom, right, top, spacing, heights);
            if (!world.TryConstructTerrain(new[] { trench }))
                throw new InvalidOperationException("Could not place the Witness practice trench.");
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }
    }
}
