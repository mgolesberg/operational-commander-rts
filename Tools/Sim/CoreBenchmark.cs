using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

internal static class CoreBenchmark
{
    private const int Samples = 300;
    private const int Seed = 1234;

    internal static void Run(int kilometers, int population, bool indexed)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var timer = Stopwatch.StartNew();
        int stride = checked(kilometers * Heightfield.SamplesPerTile + 1);
        var field = new Heightfield(kilometers, kilometers, new short[checked(stride * stride)]);
        var world = new Simulation(population, field.WidthCm, field.HeightCm, Seed,
            new[] { new UnitType(80, 120, 180, 10) }, field);
        var spawn = new Command[population];
        var move = new Command[population];
        var random = new Pcg32(Seed, 0);
        for (int i = 0; i < population; i++)
        {
            int x = (int)(random.Next() % (uint)field.WidthCm);
            int y = (int)(random.Next() % (uint)field.HeightCm);
            spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: x, y: y);
            int vx = 1000 + (int)(random.Next() % 3000);
            int vy = (int)(random.Next() % 3000) - 1500;
            move[i] = new Command(0, (uint)i, CommandKind.SetVelocity, (uint)i + 1, vx, vy);
        }
        world.Step(spawn);
        world.Step(move);
        var nearby = new List<uint>();
        if (indexed) world.QueryUnits(new BoundsCm(0, 0, 0, 0), nearby, out _);
        double coldMs = timer.Elapsed.TotalMilliseconds;
        for (int i = 0; i < 50; i++) world.Step(Array.Empty<Command>());

        using var snapshot = new MemoryStream(16 * population);
        using var writer = new BinaryWriter(snapshot);
        var timing = new double[Samples];
        var records = new double[Samples / 10];
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Samples; i++)
        {
            long started = Stopwatch.GetTimestamp();
            world.Step(Array.Empty<Command>());
            timing[i] = MillisecondsSince(started);
            if (i % 10 == 0)
            {
                started = Stopwatch.GetTimestamp();
                snapshot.Position = 0;
                for (int unit = 0; unit < world.Count; unit++)
                {
                    UnitSnapshot point = world.GetUnit(unit);
                    writer.Write(point.Id);
                    writer.Write(point.X);
                    writer.Write(point.Y);
                    writer.Write(point.Z);
                }
                records[i / 10] = MillisecondsSince(started);
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Array.Sort(timing);
        Array.Sort(records);
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"{kilometers} km, {population} units, {population / (double)(kilometers * kilometers):F2} units/km2, " +
            $"cold {coldMs:F2} ms, peak working set {process.PeakWorkingSet64 / 1000000.0:F2} MB, " +
            $"p50 {Percentile(timing, 0.5):F3} ms, p95 {Percentile(timing, 0.95):F3} ms, " +
            $"p99 {Percentile(timing, 0.99):F3} ms, {allocated / (double)Samples:F2} B/tick, " +
            $"snapshot p95 {Percentile(records, 0.95):F3} ms / {snapshot.Length} B per record batch");

        if (indexed)
        {
            int extent = 400000;
            int center = field.WidthCm / 2;
            var query = new BoundsCm(center - extent, center - extent, center + extent, center + extent);
            var queries = new double[100];
            world.QueryUnits(query, nearby, out int candidates);
            for (int i = 0; i < queries.Length; i++)
            {
                long started = Stopwatch.GetTimestamp();
                world.QueryUnits(query, nearby, out candidates);
                queries[i] = MillisecondsSince(started);
            }
            Array.Sort(queries);
            Console.WriteLine($"4 km half-width square query p95 {Percentile(queries, 0.95):F3} ms, " +
                $"{candidates} candidates, {nearby.Count} results");
        }

        var edits = new double[256];
        var heights = new[] { 0, 0, 0, 0, -100, 0, 0, 0, 0 };
        var batch = new SurfacePatch[1];
        for (int i = 0; i < edits.Length; i++)
        {
            int x = i * 1500;
            batch[0] = new SurfacePatch((uint)i + 1, FeatureKind.Trench, 0, 0, SurfaceFlags.None,
                x, 0, x + 1000, 1000, 500, heights);
            long started = Stopwatch.GetTimestamp();
            world.Step(Array.Empty<Command>(), batch, out bool accepted);
            edits[i] = MillisecondsSince(started);
            if (!accepted) throw new InvalidOperationException("Benchmark placement failed.");
        }
        Array.Sort(edits);
        Console.WriteLine($"256 construction ticks p95 {Percentile(edits, 0.95):F3} ms, p99 {Percentile(edits, 0.99):F3} ms");
    }

    private static double MillisecondsSince(long started) =>
        (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency);

    private static double Percentile(double[] sorted, double fraction) =>
        sorted[(int)Math.Ceiling(fraction * sorted.Length) - 1];
}
