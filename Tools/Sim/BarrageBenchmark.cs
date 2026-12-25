using System;
using System.Diagnostics;
using OCP;
using Sim.Core;

internal static class BarrageBenchmark
{
    // Ten repeated impact sites per density. The 100 x 1000 case necessarily reuses targets.
    internal static void Run(int samples, bool gateOnly)
    {
        if (samples < 1) throw new ArgumentOutOfRangeException(nameof(samples));
        var sim = GameplaySim.Flat(10000, 10000, 1234, 50000);
        var random = new SimXorShift(1234);
        int[] sizes = { 50, 100, 500, 1000 };
        var centers = new PointCm[4, 10];
        for (int row = 0; row < sizes.Length; row++)
        for (int site = 0; site < 10; site++)
        {
            int x = 500 + site * 800, y = 500 + row * 800;
            centers[row, site] = new PointCm(x * 100, y * 100, 0);
            for (int i = 0; i < sizes[row]; i++)
            {
                double angle = random.NextQ30() * Math.PI * 2 / SimFixed.OneQ30;
                double r = 49 * Math.Sqrt((i + .5) / sizes[row]);
                Spawn(sim, x + (float)(Math.Cos(angle) * r), y + (float)(Math.Sin(angle) * r));
            }
        }
        for (int i = sim.world.Count; i < 50000; i++)
            Spawn(sim, 100 + i % 400 * 20, 4000 + i / 400 * 20);

        var scene = new Simulation.ExplosionScene(sim.world, sim.map);
        var eq = new ExplosionEquations(200, 1000, 4000, 24000);
        Console.WriteLine("layout bursts targets median_ms p95_ms p99_ms rejects rays tests bytes_per_batch");
        foreach (string layout in new[] { "flat", "mixed", "obstructed" })
        {
            // Add opaque walls at alternating sites, then at every site.
            if (layout != "flat")
                for (int row = 0; row < sizes.Length; row++)
                for (int site = layout == "mixed" ? 0 : 1; site < 10; site += 2)
                {
                    var p = centers[row, site];
                    sim.world.SetBuildingRayBox(new Occluder((uint)(1 + row * 10 + site),
                        new PointCm(p.X + 100, p.Y - 3000, 0), new PointCm(p.X + 200, p.Y + 3000, 300), SurfaceFlags.BlocksRays));
                }
            foreach (var (count, row) in new[] { (50, 1), (1, 0), (1, 2), (10, 1), (50, 2), (100, 3) })
            {
                if (gateOnly && (count != 50 || row != 1)) continue;
                var times = new double[samples];
                long bytes = 0, tests = 0, rays = 0, rejected = 0;
                for (int i = -Math.Min(100, samples); i < samples; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    for (int b = 0; b < count; b++)
                    {
                        scene.Resolve(centers[row, (b + Math.Abs(i)) % 10], eq, (ulong)((i + 101) * 100 + b), 1, false);
                        if (i < 0) continue;
                        tests += scene.Tests;
                        rays += scene.Rays;
                        rejected += scene.Rejected;
                    }
                    if (i < 0) continue;
                    times[i] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                }
                Array.Sort(times);
                double P(double fraction) => times[(int)Math.Ceiling(samples * fraction) - 1];
                Console.WriteLine($"{layout} {count} {sizes[row]} {P(.5):F3} {P(.95):F3} {P(.99):F3} " +
                    $"{rejected/samples} {rays/samples} {tests/samples} {bytes/(double)samples:F1}");
                if (sim.world.Count != 50000) throw new InvalidOperationException("Benchmark fixture lost units.");
            }
        }
    }

    static void Spawn(GameplaySim sim, float x, float y) =>
        sim.Spawn(new SpawnArgs { x = x, z = y, radius = .25f, topY = 1.8f, hp = int.MaxValue });
}
