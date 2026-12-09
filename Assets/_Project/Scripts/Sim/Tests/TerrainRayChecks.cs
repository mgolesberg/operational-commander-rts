using System;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    internal static class TerrainRayChecks
    {
        internal static void Run()
        {
            var flat = new Heightfield(1, 1, new short[201 * 201]);
            var world = NewWorld(flat);
            var query = new TerrainRayQuery(world);
            var start = new PointCm(0, 500, 100);
            var end = new PointCm(3000, 500, 100);
            Require(!query.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _), "horizontal over flat ground");
            Require(query.TryFirstContact(start, new PointCm(0, 500, -100), SurfaceFlags.BlocksRays, out var floor)
                && floor.SurfaceId == 0 && 2 * floor.Numerator == floor.Denominator, "base ground at half segment");
            var rays = Ridge(11, 500, SurfaceFlags.BlocksRays);
            var vision = Ridge(12, 1500, SurfaceFlags.BlocksVision);
            world.Step(Array.Empty<Command>(), new[] { rays, vision }, out bool placed);
            Require(placed, "two material patches placed");
            Require(query.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out var hit) && hit.SurfaceId == 11
                && 9 * hit.Numerator == 2 * hit.Denominator, "exact entry to ray-blocking slope");
            Require(query.TryFirstContact(start, end, SurfaceFlags.BlocksVision, out hit) && hit.SurfaceId == 12 &&
                9 * hit.Numerator == 5 * hit.Denominator, "visibility selects a different material");
            Require(!query.TryFirstContact(start, end, SurfaceFlags.BlocksMovement, out _),
                "visibility and ray flags do not imply movement blocking");
            Require(!query.TryFirstContact(new PointCm(0, 500, 300), new PointCm(3000, 500, 300),
                SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision, out _), "exact ridge tangent stays clear");
            Require(!query.TryFirstContact(new PointCm(0, 1000, 100), new PointCm(3000, 1000, 100),
                SurfaceFlags.BlocksRays, out _), "north feature boundary is half-open");
            Require(query.TryFirstContact(new PointCm(int.MinValue, 500, 100),
                new PointCm(int.MaxValue, 500, 100), SurfaceFlags.BlocksRays, out hit) && hit.SurfaceId == 11,
                "map-clipped extreme segment");

            var samples = new short[201 * 201];
            for (int y = 0; y <= 200; y++) samples[y * 201 + 2] = 30;
            var hill = new Heightfield(1, 1, samples);
            var cutWorld = NewWorld(hill);
            var cutQuery = new TerrainRayQuery(cutWorld);
            Require(cutQuery.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out hit) && hit.SurfaceId == 0,
                "unedited base ridge blocks");
            var heights = new int[15];
            for (int y = 0; y < 3; y++)
            for (int x = 0; x < 5; x++)
                heights[y * 5 + x] = y == 1 ? 0 : hill.ElevationCm(500 + x * 250, 250 + y * 250);
            var cut = new SurfacePatch(15, FeatureKind.Trench, 0, 0, SurfaceFlags.BlocksRays,
                500, 250, 1500, 750, 250, heights);
            cutWorld.Step(Array.Empty<Command>(), new[] { cut }, out placed);
            Require(placed && !cutQuery.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _),
                "detailed cut replaces base triangles");
            Console.WriteLine("Authoritative terrain ray and material checks passed.");
        }

        private static SurfacePatch Ridge(uint id, int x, SurfaceFlags flags) =>
            new SurfacePatch(id, FeatureKind.Berm, 0, 0, flags, x, 0, x + 1000, 1000,
                500, new[] { 0, 0, 0, 0, 300, 0, 0, 0, 0 });

        private static Simulation NewWorld(Heightfield ground) => new Simulation(1, ground.WidthCm, ground.HeightCm,
            1234, new[] { new UnitType(80, 100, 180, 10) }, ground);

        private static void Require(bool accepted, string name)
        {
            if (!accepted) throw new InvalidOperationException(name);
        }
    }
}
