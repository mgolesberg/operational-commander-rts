using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

// Integrated tick workload for F-021: group search and steering share the tick
// with movement, the spatial index, large-area queries, terrain ray samples,
// 1 Hz recording, periodic construction and controller refresh batches.
internal static class GroupBenchmark
{
    private const int Seed = 1234;
    private const int Ticks = 300;
    private const int RaysPerTick = 64;
    private const int MembersPerGroup = 64;
    private const ushort GroupProfile = 0;

    internal static void Run(int kilometers, int population, int warmupTicks)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string csv = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv"));
        var costs = new TerrainCosts(csv);
        var timer = Stopwatch.StartNew();
        int stride = checked(kilometers * Heightfield.SamplesPerTile + 1);
        var field = new Heightfield(kilometers, kilometers, new short[checked(stride * stride)]);
        var types = new[]
        {
            new UnitType(100, 100, 200, 10, 0, true),
            new UnitType(100, 100, 200, 10, 1, true),
            new UnitType(300, 600, 250, 48, 2, true),
            new UnitType(100, 100, 200, 10, 3, true),
            new UnitType(270, 490, 220, 82, 4, true)
        };
        var world = new Simulation(population, field.WidthCm, field.HeightCm, Seed, types, field);
        world.BindGroupNavigation(new GroupNavigationBinding(costs,
            (x, y) => new TerrainProfile(GroundKind.Even),
            (loco, from, to) => true,
            new[] { 2500, 16670, 34700, 2500, 17780 }));

        var random = new Pcg32(Seed, 0);
        var spawn = new Command[population];
        var regions = new Dictionary<long, List<uint>>();
        for (int i = 0; i < population; i++)
        {
            int x = (int)(random.Next() % (uint)field.WidthCm);
            int y = (int)(random.Next() % (uint)field.HeightCm);
            spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: x, y: y,
                type: (ushort)(i % types.Length));
            long region = ((long)(x / Heightfield.TileCm) << 32) | (uint)(y / Heightfield.TileCm);
            if (!regions.TryGetValue(region, out List<uint> members))
            {
                members = new List<uint>();
                regions.Add(region, members);
            }
            members.Add((uint)i + 1);
        }
        world.Step(spawn);

        // Drifters exercise the plain movement path; the rest form massed
        // region-local groups with a shared destination per region.
        var drift = new List<Command>();
        var order = new List<Command>();
        uint sequence = (uint)population;
        int groupId = 0;
        foreach (var entry in regions)
        {
            int regionX = (int)(entry.Key >> 32);
            int regionY = (int)entry.Key;
            int destX = Math.Min(field.WidthCm - 1, (regionX + 2) * Heightfield.TileCm + Heightfield.TileCm / 2);
            int destY = Math.Min(field.HeightCm - 1, regionY * Heightfield.TileCm + Heightfield.TileCm / 2);
            for (int start = 0; start < entry.Value.Count; start += MembersPerGroup)
            {
                groupId++;
                int end = Math.Min(start + MembersPerGroup, entry.Value.Count);
                for (int i = start; i < end; i++)
                {
                    if (end - start < MembersPerGroup / 2 && entry.Value.Count > MembersPerGroup)
                    {
                        drift.Add(new Command(0, sequence++, CommandKind.SetVelocity, entry.Value[i],
                            1000 + (int)(random.Next() % 3000), (int)(random.Next() % 3000) - 1500));
                    }
                    else
                    {
                        order.Add(new Command(0, sequence++, CommandKind.GroupMove, entry.Value[i],
                            destX, destY, groupId, GroupProfile));
                    }
                }
            }
        }
        long formationStart = Stopwatch.GetTimestamp();
        world.Step(order.ToArray());
        double formationMs = MillisecondsSince(formationStart);
        if (drift.Count > 0) world.Step(drift.ToArray());
        double coldMs = timer.Elapsed.TotalMilliseconds;

        var queries = new List<uint>();
        world.QueryUnits(new BoundsCm(0, 0, 0, 0), queries, out _);
        var occlusion = new SimTerrainShotOcclusion(world);
        for (int i = 0; i < warmupTicks; i++) world.Step(Array.Empty<Command>());
        int readyGroups = 0;
        for (int g = 1; g <= groupId; g++)
            if (world.GetGroupStatus(0, g) == GroupStatus.Ready) readyGroups++;

        var timing = new double[Ticks];
        var records = new double[Ticks / 10];
        var queryMs = new double[Ticks / 10];
        using var snapshot = new MemoryStream(16 * population);
        using var writer = new BinaryWriter(snapshot);
        var edits = new List<double>();
        var refreshMs = new List<double>();
        int editPatch = 0;
        int editStride = Math.Max(2000, field.WidthCm / 10);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long allocStep = 0, allocRecord = 0, allocQuery = 0, allocRays = 0;
        var refresh = new Command[order.Count];
        for (int i = 0; i < Ticks; i++)
        {
            long started = Stopwatch.GetTimestamp();
            if (i % 30 == 0 && i > 0 && Environment.GetEnvironmentVariable("SIM_NOCONSTRUCT") != "1")
            {
                int slot = editPatch++;
                int left = (slot * editStride) % (field.WidthCm - 1000);
                left -= left % 500;
                int bottom = ((slot * editStride) / Math.Max(1, field.WidthCm - 1000) * 2000) %
                    Math.Max(2000, field.HeightCm - 1000);
                bottom -= bottom % 500;
                var patch = new SurfacePatch((uint)(1000 + slot), FeatureKind.Obstacle, 0, 0,
                    SurfaceFlags.BlocksMovement, left, bottom, left + 1000, bottom + 1000, 500,
                    new int[9]);
                long editStart = Stopwatch.GetTimestamp();
                world.Step(Array.Empty<Command>(), new[] { patch }, out bool accepted);
                edits.Add(MillisecondsSince(editStart));
                if (!accepted) throw new InvalidOperationException("Benchmark placement failed.");
                world.PublishNavigation(world.TerrainRevision);
            }
            else if (i % 50 == 0 && i > 0 && Environment.GetEnvironmentVariable("SIM_NOCONSTRUCT") != "1")
            {
                order.CopyTo(refresh);
                long refreshStart = Stopwatch.GetTimestamp();
                world.Step(refresh);
                refreshMs.Add(MillisecondsSince(refreshStart));
            }
            else
            {
                long phase = GC.GetAllocatedBytesForCurrentThread();
                world.Step(Array.Empty<Command>());
                allocStep += GC.GetAllocatedBytesForCurrentThread() - phase;
            }
            timing[i] = MillisecondsSince(started);
            if (i % 10 == 0)
            {
                started = Stopwatch.GetTimestamp();
                long phase = GC.GetAllocatedBytesForCurrentThread();
                snapshot.Position = 0;
                for (int unit = 0; unit < world.Count; unit++)
                {
                    UnitSnapshot point = world.GetUnit(unit);
                    writer.Write(point.Id);
                    writer.Write(point.X);
                    writer.Write(point.Y);
                    writer.Write(point.Z);
                }
                allocRecord += GC.GetAllocatedBytesForCurrentThread() - phase;
                records[i / 10] = MillisecondsSince(started);
                started = Stopwatch.GetTimestamp();
                phase = GC.GetAllocatedBytesForCurrentThread();
                int extent = 400000;
                int center = field.WidthCm / 2;
                world.QueryUnits(new BoundsCm(center - extent, center - extent,
                    center + extent, center + extent), queries, out _);
                allocQuery += GC.GetAllocatedBytesForCurrentThread() - phase;
                queryMs[i / 10] = MillisecondsSince(started);
            }
            long rayPhase = GC.GetAllocatedBytesForCurrentThread();
            for (int r = 0; r < RaysPerTick; r++)
            {
                int a = (int)((r * 7919L + i) % world.Count);
                int b = (int)((a * 104729L + 13) % world.Count);
                UnitSnapshot first = world.GetUnit(a);
                UnitSnapshot second = world.GetUnit(b);
                occlusion.HasLineOfSight(first.X * 0.01f, first.Z * 0.01f + 2f, first.Y * 0.01f,
                    second.X * 0.01f, second.Z * 0.01f + 2f, second.Y * 0.01f);
            }
            allocRays += GC.GetAllocatedBytesForCurrentThread() - rayPhase;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Array.Sort(timing);
        Array.Sort(records);
        Array.Sort(queryMs);
        using var process = Process.GetCurrentProcess();
        using var checkpoint = new MemoryStream();
        world.WriteCheckpoint(checkpoint);
        double refreshMean = 0;
        foreach (double sample in refreshMs) refreshMean += sample;
        if (refreshMs.Count > 0) refreshMean /= refreshMs.Count;
        Console.WriteLine($"alloc/step {allocStep / (double)Ticks:F0} B, record {allocRecord / (double)Ticks:F0} B, " +
            $"query {allocQuery / (double)Ticks:F0} B, rays {allocRays / (double)Ticks:F0} B per tick");
        Console.WriteLine($"{kilometers} km, {population} units in {groupId} groups " +
            $"(+{drift.Count} drifters), {readyGroups} routes ready after {warmupTicks} warmup ticks, " +
            $"cold {coldMs:F2} ms (formation {formationMs:F2} ms), " +
            $"peak working set {process.PeakWorkingSet64 / 1000000.0:F2} MB, " +
            $"p50 {Percentile(timing, 0.5):F3} ms, p95 {Percentile(timing, 0.95):F3} ms, " +
            $"p99 {Percentile(timing, 0.99):F3} ms, {allocated / (double)Ticks:F2} B/tick, " +
            $"snapshot p95 {Percentile(records, 0.95):F3} ms / {snapshot.Length} B per record batch, " +
            $"query p95 {Percentile(queryMs, 0.95):F3} ms, " +
            $"controller {refreshMean:F3} ms per refresh " +
            $"({(population == 0 ? 0 : refreshMean / (population / 1000.0)):F3} ms per 1k units), " +
            $"checkpoint {checkpoint.Length} B");
        if (edits.Count > 0)
        {
            edits.Sort();
            Console.WriteLine($"{edits.Count} construction ticks p95 {Percentile(edits, 0.95):F3} ms, " +
                $"p99 {Percentile(edits, 0.99):F3} ms");
        }
    }

    private static double MillisecondsSince(long started) =>
        (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency);

    private static double Percentile(double[] sorted, double fraction) =>
        sorted[(int)Math.Ceiling(fraction * sorted.Length) - 1];

    private static double Percentile(List<double> sorted, double fraction) =>
        sorted[(int)Math.Ceiling(fraction * sorted.Count) - 1];
}
