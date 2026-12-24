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
            VerifyWorldRayObjects(flat);
            var world = NewWorld(flat);
            world.SetBuildingRayBox(new Occluder(42, new PointCm(1500, 450, 0),
                new PointCm(9500, 550, 200), SurfaceFlags.BlocksRays));
            var building = world.TraceRay(new PointCm(100, 500, 100), new PointCm(200, 500, 100));
            Require(building.Object.Kind == RayTerminationKind.Building && building.Object.Id == 42 &&
                building.Point.X == 1500, "oversized building candidate returns its entry point");
            world.RemoveBuildingRayBox(42);
            var clear = world.TraceRay(new PointCm(100, 500, 100), new PointCm(200, 500, 100));
            Require(clear.Object.Kind == RayTerminationKind.MapBoundary && clear.Point.X == world.WidthCm,
                "clear world ray travels beyond its aim point to the map edge");
            var downward = world.TraceRay(new PointCm(100, 500, 100), new PointCm(100, 500, 50));
            Require(downward.Object.Kind == RayTerminationKind.Terrain && downward.Object.Id == 0 &&
                downward.Point.Z == 0, "vertical world ray reaches base terrain beyond its aim point");
            var upward = world.TraceRay(new PointCm(100, 500, 100), new PointCm(100, 500, 200));
            Require(upward.Object.Kind == RayTerminationKind.MapBoundary && upward.Point.Z == 400000,
                "vertical world ray reaches the 4000 m sky ceiling");
            var high = world.TraceRay(new PointCm(100, 500, 300000), new PointCm(100, 500, 0));
            Require(high.Object.Kind == RayTerminationKind.Terrain && high.Object.Id == 0 &&
                high.Point.Z == 0, "world ray from below the 4000 m ceiling reaches base terrain");
            var query = new TerrainRayQuery(world);
            var start = new PointCm(0, 500, 100);
            var end = new PointCm(3000, 500, 100);
            Require(!query.TryFirstContact(start, end, SurfaceFlags.BlocksRays, out _), "horizontal over flat ground");
            Require(query.TryFirstContact(start, new PointCm(0, 500, -100), SurfaceFlags.BlocksRays, out var floor)
                && floor.SurfaceId == 0 && 2 * floor.Numerator == floor.Denominator, "base ground at half segment");
            var rays = Ridge(11, 500, SurfaceFlags.BlocksRays);
            var vision = Ridge(12, 1500, SurfaceFlags.BlocksVision);
            world.Step(Array.Empty<Command>(), new[] { rays, vision }, out bool placed);
            var berm = world.TraceRay(start, new PointCm(100, 500, 100));
            Require(berm.Object.Kind == RayTerminationKind.Terrain && berm.Object.Id == 11 &&
                berm.Point.X == 667, "world ray returns edited terrain contact and stable surface ID");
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

        internal static void Benchmark()
        {
            const int units = 10000;
            const int samples = 10000;
            var ground = new Heightfield(10, 10, new short[2001 * 2001]);
            Console.WriteLine(Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"));
            foreach (bool clustered in new[] { false, true })
            {
                var world = new Simulation(units, ground.WidthCm, ground.HeightCm, 1234,
                    new[] { new UnitType(80, 100, 180, 10) }, ground);
                var random = new Random(1234);
                var spawns = new Command[units];
                for (int i = 0; i < units; i++)
                    spawns[i] = new Command(0, (uint)i, CommandKind.Spawn,
                        x: random.Next(clustered ? 450000 : 1000, clustered ? 550000 : 999000),
                        y: random.Next(clustered ? 450000 : 1000, clustered ? 550000 : 999000));
                world.Step(spawns);
                var refresh = System.Diagnostics.Stopwatch.StartNew();
                world.QueryUnits(new BoundsCm(0, 0, 0, 0), new System.Collections.Generic.List<uint>(), out _);
                refresh.Stop();
                var starts = new PointCm[samples];
                var targets = new PointCm[samples];
                for (int i = 0; i < samples; i++)
                {
                    int y = random.Next(400000, 600000);
                    starts[i] = new PointCm(1000, y, 100);
                    targets[i] = new PointCm(2000, y + random.Next(-30, 31), 100);
                }

                var indexed = new RayTermination[samples];
                var elapsed = new long[samples];
                double indexedP95 = 0;
                foreach (bool scan in new[] { false, true })
                {
                    int warmup = scan ? 512 : samples;
                    for (int i = 0; i < warmup; i++) world.TraceRay(starts[i], targets[i], default, scan);
                    long candidates = 0;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < samples; i++)
                    {
                        long start = System.Diagnostics.Stopwatch.GetTimestamp();
                        var hit = world.TraceRay(starts[i], targets[i], default, scan);
                        elapsed[i] = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                        candidates += world.RayUnitCandidates;
                        if (!scan) indexed[i] = hit;
                        else Require(hit.Object.Equals(indexed[i].Object) && hit.Point.X == indexed[i].Point.X &&
                            hit.Point.Y == indexed[i].Point.Y && hit.Point.Z == indexed[i].Point.Z,
                            "scale benchmark must agree with full scan");
                    }
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    Array.Sort(elapsed);
                    double p95 = elapsed[9499] * 1000000.0 / System.Diagnostics.Stopwatch.Frequency;
                    Console.WriteLine($"{(clustered ? "clustered" : "sparse")} {(scan ? "scan" : "indexed")}: " +
                        $"p95 {p95:F2} us, {candidates / (double)samples:F2} candidates/ray, {bytes} bytes; " +
                        $"index build {refresh.Elapsed.TotalMilliseconds:F2} ms");
                    if (!scan)
                    {
                        indexedP95 = p95;
                        Require(bytes == 0, "steady-state ray benchmark must allocate zero bytes");
                    }
                    else Require(indexedP95 < p95, "indexed p95 must beat full scan");
                }
            }
        }

        private static void VerifyWorldRayObjects(Heightfield flat)
        {
            const int count = 256;
            var world = new Simulation(count, flat.WidthCm, flat.HeightCm, 1234,
                new[] { new UnitType(80, 100, 180, 10) }, flat);
            var random = new Random(1234);
            var spawns = new Command[count];
            for (int i = 0; i < count; i++)
                spawns[i] = new Command(0, (uint)i, CommandKind.Spawn,
                    x: random.Next(1000, 99000), y: random.Next(100, 9900));
            world.Step(spawns);

            for (int i = 0; i < 10000; i++)
            {
                int y = random.Next(10000);
                uint id = 0;
                int x = world.WidthCm;
                foreach (var spawn in spawns)
                {
                    if (Math.Abs(spawn.Y - y) > 50 || spawn.X - 40 >= x) continue;
                    x = spawn.X - 40;
                    id = spawn.Sequence + 1;
                }
                var hit = world.TraceRay(new PointCm(0, y, 100), new PointCm(1, y, 100));
                Require(hit.Point.X == x && hit.Point.Y == y && hit.Point.Z == 100 &&
                    hit.Object.Id == id && hit.Object.Kind ==
                    (id == 0 ? RayTerminationKind.MapBoundary : RayTerminationKind.Unit),
                    "indexed world ray matches seeded full scan");
            }

            var first = world.GetUnit(0);
            var origin = new PointCm(first.X, first.Y, 100);
            var aim = new PointCm(first.X + 1, first.Y, 100);
            var inside = world.TraceRay(origin, aim);
            Require(inside.Object.Id == first.Id && inside.Point.X == first.X, "inside box contact");
            Require(!world.TraceRay(origin, aim, inside.Object).Object.Equals(inside.Object), "excluded box");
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
