using System;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Tests;

internal static class RegressionChecks
{
    internal static void Run(string terrainCsv)
    {
        DeterminismChecks.Verify();
        TerrainContentChecks.Run(terrainCsv);
        // F-022 authority migration: order rays and blast exposures resolve
        // against Sim terrain mirrors. The standalone Run.ps1 scripts keep the
        // legacy MapData-sampling baseline green.
        var commandsMap = CommandSim.CreateDefaultMap();
        var trenchMap = TrenchSim.CreateDefaultMap();
        int failures = UnitCommandVerify.Run(terrainCsv, SimTerrainAuthority.OrderBookResolver(commandsMap))
            + TrenchRatVerify.Run(SimTerrainAuthority.OrderBookResolver(trenchMap))
            + ArmorVerify.Run() + BlastProbe.Run(SimTerrainAuthority.Mirror);
        GroupOrderChecks.Run(terrainCsv);
        OrderAuthorityChecks.Run(terrainCsv);

        var ground = new Heightfield(1, 1, new short[201 * 201]);
        var world = new Simulation(1, 100000, 100000, 1234, new[] { new UnitType(300, 600, 250, 48) }, ground);
        string baseline = BalanceMatrix.Run();
        string migrated = BalanceMatrix.Run(new CenteredRange(new SimTerrainShotOcclusion(world)));
        if (!baseline.Contains("MATRIX OK") || !string.Equals(baseline, migrated, StringComparison.Ordinal))
            throw new InvalidOperationException("BalanceMatrix differs between the reference and authoritative Sim terrain.");
        Console.Write(migrated);
        Console.WriteLine("All 35 balance cells agree with the existing resolver on Sim terrain.");
        CheckSimRectangles();
        CheckSimArmor();
        CheckSimExplosionCover();
        if (failures != 0) throw new InvalidOperationException($"{failures} gameplay regression checks failed.");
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
                    maxDistance = 40f, excludeIndex = -1, baseDamage = 10f, coverMultiplier = 1f };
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
        var ground = new Heightfield(1, 1, new short[201 * 201]);
        var world = new Simulation(1, 100000, 100000, 1234, new[] { new UnitType(100, 100, 200, 10) }, ground);
        var resolver = new OccludedDirectRayResolver(new SimTerrainShotOcclusion(world));
        var cases = new[] { (Armor: 0, Min: 0f, Max: 0f), (Armor: 3, Min: 0f, Max: 0f),
            (Armor: 100, Min: 0f, Max: 0f), (Armor: 2, Min: 0.5f, Max: 0.9f) };
        foreach (var armor in cases)
        {
            var baseline = new ArmorSim(1234);
            var migrated = new ArmorSim(1234, resolver);
            baseline.SpawnShooter(100.5f, 100.5f);
            migrated.SpawnShooter(100.5f, 100.5f);
            int a = baseline.SpawnTarget(150.5f, 100.5f, armor.Armor, armor.Min, armor.Max);
            int b = migrated.SpawnTarget(150.5f, 100.5f, armor.Armor, armor.Min, armor.Max);
            for (int tick = 0; tick < 300; tick++)
            {
                baseline.Tick(1f / 30f);
                migrated.Tick(1f / 30f);
            }
            if (baseline.firedTotal != 5 || migrated.firedTotal != 5 || baseline.Loss(a) != migrated.Loss(b))
                throw new InvalidOperationException("Armor diverged from the reference on Sim terrain.");
        }
        Console.WriteLine("Four seeded armor configurations match the reference resolver on Sim terrain.");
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

    // The fixture measures volleys around the origin; the Sim map is half-open
    // from zero. Only the terrain query needs the translated range coordinates.
    private sealed class CenteredRange : IShotOcclusion
    {
        private readonly IShotOcclusion terrain;
        internal CenteredRange(IShotOcclusion terrain) => this.terrain = terrain;
        public float MaximumElevationM => terrain.MaximumElevationM;
        public float FirstBlocker(DirectShot shot, float limit)
        {
            shot.ox += 500f;
            shot.oz += 500f;
            return terrain.FirstBlocker(shot, limit);
        }
    }
}
