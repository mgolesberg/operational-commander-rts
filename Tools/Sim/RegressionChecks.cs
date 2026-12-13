using System;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;
using Sim.Tests;

internal static class RegressionChecks
{
    internal static void Run(string terrainCsv)
    {
        DeterminismChecks.Verify();
        TerrainContentChecks.Run(terrainCsv);
        // OrderBook deletion: every order gate runs through Simulation.Step on
        // Sim terrain. BlastProbe keeps its MapData-sampling exposure math
        // and resolves it against a Sim terrain mirror.
        int failures = UnitCommandVerify.Run(terrainCsv)
            + TrenchRatVerify.Run()
            + ArmorVerify.Run() + BlastProbe.Run();
        GroupOrderChecks.Run(terrainCsv);
        OrderAuthorityChecks.Run(terrainCsv);

        string baseline = BalanceMatrix.Run(clipToMap: true);
        string migrated = BalanceMatrix.Run();
        if (!string.Equals(baseline, migrated, StringComparison.Ordinal))
            throw new InvalidOperationException("Independent Sim worlds produced different balance results.");
        Console.Write(migrated);
        Console.WriteLine("All 35 balance cells agree between bounded and direct Sim terrain queries.");
        CheckSimRectangles();
        CheckSimArmor();
        CheckSimExplosionCover();
        CheckSharedTerrainQueries();
        if (!migrated.Contains("MATRIX OK")) failures++;
        if (failures != 0) throw new InvalidOperationException($"{failures} gameplay regression checks failed.");
    }

    private static void CheckSharedTerrainQueries()
    {
        var field = SimTerrainQueries.FlatHeightfield(400, 400);
        var world = new Simulation(2, field.WidthCm, field.HeightCm, 1234,
            new[] { new UnitType(100, 100, 200, 10, grounded: true) }, field);
        var map = new SimTerrainQueries(world, 400, 400);
        map.AddHull(8.5f, 8.5f, 2f);
        if (world.TerrainRevision != 1 || map.HeightAt(8, 8) != 1 ||
            Math.Abs(map.FirstTerrainContact(8.5f, 4f, 8.5f, 0f, -1f, 0f, 10f) - 3f) > 0.001f ||
            !float.IsPositiveInfinity(map.FirstTerrainContact(401f, 4f, 8.5f, 0f, -1f, 0f, 10f)))
            throw new InvalidOperationException("Terrain adapter disagrees with Sim wreck height, rays, or playable bounds.");
        world.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 850, y: 850) });
        if (!world.TryGetUnit(1, out UnitSnapshot unit) || unit.Z != 100 || unit.SurfaceId == 0)
            throw new InvalidOperationException("Sim movement and OrderBook terrain read different wreck surfaces.");

        using var checkpoint = new System.IO.MemoryStream();
        world.WriteCheckpoint(checkpoint);
        checkpoint.Position = 0;
        var restored = Simulation.ReadCheckpoint(checkpoint, field);
        if (new SimTerrainQueries(restored, 400, 400).HeightAt(8, 8) != 1)
            throw new InvalidOperationException("The shared terrain lost its wreck on checkpoint restore.");
        Console.WriteLine("Sim terrain queries and Sim grounding share the checkpointed wreck surface.");
    }

    private static void CheckSimRectangles()
    {
        // Centimeter dimensions from the four active unit cards.
        var types = new[] { new UnitType(100, 100, 200, 10), new UnitType(300, 600, 250, 48),
            new UnitType(360, 686, 226, 180), new UnitType(270, 490, 220, 82) };
        var samples = new Pcg32(1234, 12);
        var rolls = new XorShift(1234);
        const int center = 2000;
        foreach (UnitType type in types)
        {
            int halfWidth = type.WidthCm / 2, halfLength = type.LengthCm / 2;
            var sim = new BoxOcclusion(new[] { new Occluder(1, new PointCm(center - halfWidth, center - halfLength, 0),
                new PointCm(center + halfWidth, center + halfLength, type.HeightCm), SurfaceFlags.BlocksRays) });
            var bodies = new[] { new CombatBody { x = 20f, z = 20f, halfWidth = halfWidth * 0.01f,
                halfLength = halfLength * 0.01f, topY = type.HeightCm * 0.01f } };
            var shot = new DirectShot[1];
            var hit = new DirectHit[1];
            for (int i = 0; i < 256; i++)
            {
                int y = center - halfLength - 50 + (int)(samples.Next() % (uint)(2 * halfLength + 101));
                int z = 1 + (int)(samples.Next() % (uint)(type.HeightCm + 100));
                // Avoid float conversion ambiguity at the exact upper boundaries.
                if (y == center - halfLength || y == center + halfLength) y++;
                if (z == type.HeightCm) z++;
                bool blocked = sim.FirstBlocker(new PointCm(0, y, z), new PointCm(4000, y, z),
                    SurfaceFlags.BlocksRays) == 1;
                shot[0] = new DirectShot { oy = z * 0.01f, oz = y * 0.01f, dx = 1f,
                    maxDistance = 40f, excludeIndex = -1, baseDamage = 10000 };
                DirectFire.ResolveBrute(shot, 1, bodies, 1, null, null, 0f, null, null, ref rolls, hit);
                if (blocked != (hit[0].bodyIndex == 0) ||
                    (blocked && Math.Abs(hit[0].distance - (center - halfWidth) * 0.01f) > 0.0001f))
                    throw new InvalidOperationException("Seeded rectangular hitbox diverged from the reference.");
            }
        }
        Console.WriteLine("1,024 seeded shots match the updated Sim rectangular hitboxes.");
    }

    private static void CheckSimArmor()
    {
        var cases = new[] { (Armor: 0, Min: 0f, Max: 0f), (Armor: 3, Min: 0f, Max: 0f),
            (Armor: 100, Min: 0f, Max: 0f), (Armor: 2, Min: 0.5f, Max: 0.9f) };
        foreach (var armor in cases)
        {
            var baseline = GameplaySim.Flat(400, 400, 1234u, 64);
            var migrated = GameplaySim.Flat(400, 400, 1234u, 64);
            int a = SpawnArmorPair(baseline, armor.Armor, armor.Min, armor.Max);
            int b = SpawnArmorPair(migrated, armor.Armor, armor.Min, armor.Max);
            baseline.Step(100);
            migrated.Step(100);
            if (baseline.firedTotal != migrated.firedTotal || baseline.firedTotal == 0
                || baseline.View.HP(a) != migrated.View.HP(b))
                throw new InvalidOperationException("Armor diverged between Simulation twins.");
        }
        Console.WriteLine("Four seeded armor configurations agree across Simulation twins.");
    }

    private static int SpawnArmorPair(GameplaySim sim, int directArmor, float minRed, float maxRed)
    {
        var gun = new SlotArgs();
        gun.damage = 8330;
        gun.period = 2f;
        gun.maxRange = 500f;
        gun.sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f);
        gun.traverseHalfRad = 0.3926991f;
        gun.traverseRadS = 2.0943951f;
        sim.Spawn(new SpawnArgs
        {
            x = 100.5f, z = 100.5f, yaw = 1.5707963f, side = 0, domain = DirectFireDomain.Infantry,
            hp = 10000000, radius = 0.5f, topY = 2f, topSpeed = 1.67f, rotRadS = 2.0943951f,
            slots = new[] { gun }
        });
        return sim.Spawn(new SpawnArgs
        {
            x = 150.5f, z = 100.5f, yaw = -1.5707963f, side = 1, domain = DirectFireDomain.Infantry,
            hp = 10000000, radius = 0.5f, topY = 2f, topSpeed = 1.67f, rotRadS = 2.0943951f,
            armorMin = minRed, armorMax = maxRed, armorDirect = directArmor,
            slots = new SlotArgs[0]
        });
    }

    private static void CheckSimExplosionCover()
    {
        var ground = new Heightfield(1, 1, new short[201 * 201]);
        var world = new Simulation(1, 100000, 100000, 1234, new[] { new UnitType(100, 100, 200, 10) }, ground);
        var terrain = new SimTerrainShotOcclusion(world);
        ExplosionExposure open = Cover(terrain, 0f);
        var low = new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
            500, 0, 1500, 1000, 500, new[] { 0, 0, 0, 0, 200, 0, 0, 0, 0 });
        var high = new SurfacePatch(2, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
            500, 2000, 1500, 3000, 500, new[] { 0, 0, 0, 0, 400, 0, 0, 0, 0 });
        world.Step(Array.Empty<Sim.Protocol.Command>(), new[] { low, high }, out bool accepted);
        ExplosionExposure partial = Cover(terrain, 0f);
        ExplosionExposure deep = Cover(terrain, 20f);
        if (!accepted || open.blast != 1f || open.fragments != 1f || partial.fragments != 0f ||
            deep.fragments != 0f || !(open.blast > partial.blast && partial.blast > deep.blast) ||
            deep.blast != ExplosiveDamage.FullShadowBlastMultiplier)
            throw new InvalidOperationException("Sim blast cover ordering, fragment block or transmission floor failed.");

        var burst = new PointCm(0, 500, 50);
        var feet = new PointCm(2000, 500, 0);
        var fixedPartial = SimExplosionExposure.Sample(burst, feet, 200, 100, 100, SimFixed.OneQ30, 0,
            true, false, terrain.MaximumElevationCm, terrain.ObstructionCm);
        if (Math.Abs(fixedPartial.BlastQ30 / (double)SimFixed.OneQ30 - partial.blast) > 0.000001 ||
            fixedPartial.FragmentsQ30 != 0)
            throw new InvalidOperationException("Fixed-point infantry exposure diverged from the Sim terrain ray reference.");
        var frontal = SimExplosionExposure.Sample(new PointCm(3000, 500, 50), feet, 200, 300, 600,
            SimFixed.OneQ30, 0, false, true, 300,
            (_, sample, limit) => sample.X > feet.X ? 0 : limit);
        if (!frontal.FrontArmor || frontal.FragmentsQ30 != SimFixed.OneQ30 / 4 ||
            frontal.BlastQ30 != 7 * SimFixed.OneQ30 / 16)
            throw new InvalidOperationException("Fixed-point vehicle exposure lost frontal-only protection.");

        // Matched fragment/blast streams and damage inputs isolate the exposure change.
        float openDamage = MeanDamage(open, 0);
        float shallowDamage = MeanDamage(partial, 0);
        float deepDamage = MeanDamage(deep, 0);
        if (!(openDamage > shallowDamage && shallowDamage > deepDamage &&
            MeanDamage(deep, 7) < deepDamage))
            throw new InvalidOperationException("Seeded Sim cover damage or armor ordering failed.");
        Console.WriteLine("Sim explosion terrain: 500 matched bursts per case passed open, shallow, deep, and armored cover ordering.");
    }

    private static ExplosionExposure Cover(IExplosionTerrain terrain, float offset) =>
        ExplosionExposure.Sample(terrain, 0f, 0.5f, 5f + offset, 20f, 0f, 5f + offset,
            2f, 1f, 1f, 1f, 0f, true, false);

    private static float MeanDamage(ExplosionExposure exposure, int armor)
    {
        var rng = new XorShift(1234);
        float total = 0f;
        for (int i = 0; i < 500; i++)
            total += ExplosiveDamage.ResolveGroundBurst(GroundBurstProfile.Mixed, 14f, 58f, 30f / 7f,
                400f, 0f, 0f, 20f, exposure.blast, exposure.fragments, armor, 0, false, ref rng);
        return total / 500f;
    }

}
