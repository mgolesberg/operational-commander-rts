using System;
using System.Diagnostics;
using System.Globalization;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

internal static class Program
{
    internal static int DirectEvaluations, DirectCandidates, PropelledEvaluations;
    const int Warmup = 40;
    const int Ticks = 120;

    static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Run("open-1", 200, 1);
        Run("open-3", 200, 3);
        Run("open-5", 200, 5);
        Run("partial-3", 200, 3, wallTop: 260);
        Run("blocked-3", 200, 3, wallTop: 1000);
#if !HISTORICAL
        Run("mixed-3", 200, 1, propelledMounts: 2);
#endif
        Run("open-3-1000", 500, 3);
    }

    static void Run(string name, int pairs, int directMounts, int wallTop = 0, int propelledMounts = 0)
    {
        int width = 200 + pairs * 8;
        var field = SimTerrainQueries.FlatHeightfield(width, 400);
        var sim = new Simulation(pairs * 2, field.WidthCm, field.HeightCm, 1234,
            new[] { new UnitType(1, 1, 1, 1) }, field);
        sim.InitializeGameplay(new SimTerrainQueries(sim, width, 400));

        var slots = new SlotArgs[directMounts];
        for (int s = 0; s < slots.Length; s++)
            slots[s] = new SlotArgs { damage = 1000, period = 2, maxRange = 120,
                traverseHalfRad = MathF.PI, traverseRadS = 50 };
        var indirect = new IndirectWeaponSettings
        {
            RangeMm = 200000, RapidMs = 2000, LaunchSpeedMmPerSecond = 100000,
            HighArc = true, ExplosiveYieldGrams = 10, ExponentQ30 = SimFixed.OneQ30,
            LethalUm = 100000, CasualtyUm = 1000000, BlastMhp = 1000
        };
        for (int i = 0; i < pairs; i++)
        {
            float x = 100 + 8 * i;
            int shooter = sim.SpawnGameplayUnit(new SpawnArgs { x = x, z = 100, radius = .5f,
                topY = 2, hp = 100000000, slots = slots, engageMode = EngageMode.AnyTarget,
                domain = DirectFireDomain.Vehicle });
            sim.SpawnGameplayUnit(new SpawnArgs { x = x, z = 200, radius = .5f,
                topY = wallTop == 260 ? 4 : 2, hp = 100000000, side = 1,
                domain = DirectFireDomain.Vehicle });
            for (int s = 0; s < propelledMounts; s++)
                sim.InstallIndirectWeapon(shooter, directMounts + s, indirect, 100);
        }

        if (wallTop > 0)
        {
            int z = wallTop == 260 ? 19000 : 15000;
            sim.RegisterGameplayBuilding(new Occluder(9, new PointCm(0, z - 100, 0),
                new PointCm((width - 10) * 100, z + 100, wallTop), SurfaceFlags.BlocksRays), 100000000, 0, 0);
        }

        for (int t = 0; t < Warmup; t++) sim.Step(Array.Empty<Command>());
        DirectEvaluations = DirectCandidates = PropelledEvaluations = 0;
        int direct = 0, initialPropelled = sim.IndirectLaunchCount;
        var timings = new double[Ticks];
        for (int t = 0; t < Ticks; t++)
        {
            long start = Stopwatch.GetTimestamp();
            sim.Step(Array.Empty<Command>());
            timings[t] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            direct += sim.Gameplay.FiredShots.Count;
        }
        Console.WriteLine($"{name},{direct},{sim.IndirectLaunchCount - initialPropelled}," +
            $"{DirectEvaluations},{DirectCandidates},{PropelledEvaluations}," +
            $"{Convert.ToHexString(sim.ComputeStateHash())},{string.Join(',', timings)}");
    }
}
