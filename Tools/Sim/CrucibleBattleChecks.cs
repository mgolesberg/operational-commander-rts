using System;
using System.Collections.Generic;
using OCP;

internal static class CrucibleBattleChecks
{
    internal static void Run()
    {
        const int size = 10000;
        const uint seed = 1234;
        var terrain = LargeMapPresets.CreateCrucible();
        Check(terrain, size, seed, divisor: 1);
        Check(terrain, size, seed, divisor: CrucibleBattle.SmallDivisor);
    }

    static void Check(MapData terrain, int size, uint seed, int divisor)
    {
        bool small = divisor != 1;
        var world = MapPresets.SampleHeightfieldWorld(terrain, size, seed, CrucibleBattle.Capacity / divisor, null);
        world.InitializeGameplay(new SimTerrainQueries(world, size, size, terrain));
        var match = new MatchRunner(world);
        var positions = new HashSet<(float, float)>();
        var counts = new int[2, 7];
        CrucibleBattle.Deploy(seed, 0, (kind, side, x, z) =>
        {
            Require(x >= 0 && x < 10000 && z >= (side == 0 ? 3000 : 4000) &&
                z < (side == 0 ? 6000 : 7000) && positions.Add((x, z)), "deployment bounds and occupancy");
            if (kind == CrucibleBattle.UnitKind.Infantry || kind == CrucibleBattle.UnitKind.BigBrother)
                Require(z >= 4000 && z < 6000, "shared deployment");
            if (kind == CrucibleBattle.UnitKind.Mortar || kind == CrucibleBattle.UnitKind.Sovereign)
                Require(side == 0 ? z < 4000 : z >= 6000, "rear artillery deployment");
            counts[side, (int)kind]++;
            int id = world.SpawnGameplayUnit(new SpawnArgs
            {
                x = x, z = z, side = side, hp = 30000, radius = .75f, topY = 2,
                topSpeed = 3, forwardAcceleration = 1, rotRadS = 1
            });
            if (!small) match.IssueOrder(id, UnitOrder.AttackMove, 5000, 5000);
            if (small && (kind == CrucibleBattle.UnitKind.Mortar || kind == CrucibleBattle.UnitKind.Sovereign))
            {
                bool mortar = kind == CrucibleBattle.UnitKind.Mortar;
                world.InstallIndirectWeapon(id, 0, new Sim.Core.IndirectWeaponSettings
                {
                    RangeMm = mortar ? 5600000 : 22000000, RapidMs = 2000L,
                    LaunchSpeedMmPerSecond = mortar ? 250000 : 650000,
                    ExplosiveYieldGrams = mortar ? 950 : 10000, HighArc = mortar,
                    ExponentQ30 = Sim.Core.SimFixed.OneQ30,
                    LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
                }, mortar ? 114 : 48);
            }
        }, divisor);
        int[,] expected = small
            ? new[,] { { 1000, 40, 20, 8, 6, 4, 4 }, { 1000, 40, 20, 8, 6, 2, 0 } }
            : new[,] { { 5000, 200, 100, 40, 30, 20, 20 }, { 5000, 200, 100, 40, 30, 10, 0 } };
        for (int side = 0; side < 2; side++)
            for (int kind = 0; kind < 7; kind++)
                Require(counts[side, kind] == expected[side, kind], "exact roster");
        Require(world.Count == (small ? 2158 : 10790), "all units spawned");
        match.Advance(.101f);
        for (int id = 0; id < world.Count; id++)
        {
            var order = match.Orders.GetOrderState(id);
            if (small)
                Require(order.order == UnitOrder.Idle, $"idle order on unit {id}");
            else
                Require(order.order == UnitOrder.AttackMove && order.destX == 5000 && order.destZ == 5000,
                    $"center order on unit {id}");
        }
        if (small)
        {
            Require(world.IndirectLaunchCount == 0, "artillery outside Crucible Assault defaults to explicit orders");
            for (int id = 0; id < world.Count; id++)
                if (world.HasLimitedAmmo(id))
                    match.IssueOrder(id, UnitOrder.AttackMove, 5000, 5000);
            match.Advance(.101f);
            Require(world.IndirectLaunchCount == 18 && world.IndirectLaunches.Count == 18,
                "both sides launch all eighteen opening artillery rounds on Attack Move");
            int mortars = 0, howitzers = 0;
            foreach (var launch in world.IndirectLaunches)
            {
                long planarRange = Sim.Core.SimIndirectTrajectory.RangeMm(launch.Origin, launch.Impact);
                if (launch.ExplosiveYieldGrams == 950)
                {
                    mortars++;
                    Require(launch.DurationMs * 250 >= planarRange && Math.Abs(launch.EffectRadiusM - 7f) < .01f,
                        "mortar flight time and visual scale");
                }
                else
                {
                    howitzers++;
                    Require(launch.ExplosiveYieldGrams == 10000 && launch.DurationMs * 650 >= planarRange &&
                        launch.EffectRadiusM > 15f && launch.EffectRadiusM < 16f,
                        "howitzer flight time and visual scale");
                }
            }
            Require(mortars == 12 && howitzers == 6, "both projectile profiles verified");
        }
        Require(match.AverageTickMilliseconds > 0, "tick timer sampled");
        Console.WriteLine($"Crucible seed {seed}, {world.Count} units, first movement tick {match.AverageTickMilliseconds:F2} ms.");
    }

    static void Require(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException("Crucible check failed: " + description);
    }
}
