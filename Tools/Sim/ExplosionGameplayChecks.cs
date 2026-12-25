using System;
using System.IO;
using OCP;
using Sim.Core;

internal static class ExplosionGameplayChecks
{
    static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Live explosion: " + name);
    }

    internal static void Run()
    {
        var points = new PointCm[9];
        for (int x = -2; x <= 2; x++)
        for (int y = -2; y <= 2; y++)
        for (int z = -2; z <= 2; z++)
        {
            int mask = ExplosionSilhouette.Sample(new PointCm(x, y, z), 200, 400, 300, points);
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                Require(Math.Abs(p.X) <= 100 && Math.Abs(p.Y) <= 200 && Math.Abs(p.Z) <= 150 &&
                    (Math.Abs(p.X) == 100 || Math.Abs(p.Y) == 200 || Math.Abs(p.Z) == 150), "surface");
                if (((mask >> i) & 1) != 0) Require(p.Y == 200 && y > 0, "front mask");
                else if (y > 0 && p.Y == 200)
                    Require(Math.Abs(p.X) == 100 || Math.Abs(p.Z) == 150, "shared edge");
                for (int j = 0; j < i; j++) Require(!p.Equals(points[j]), "distinct centroids");
            }
        }
        var spans = new ExplosionIntervals();
        spans.Add(0, 3 * SimFixed.OneQ30 / 4);
        spans.Add(SimFixed.OneQ30 / 2, SimFixed.OneQ30);
        spans.Add(0, 0);
        Require(spans.Depth(125) == 125, "overlap union");
        spans.Clear();
        var sim = GameplaySim.Flat(400, 400, 1234, 2);
        new TerrainRayQuery(sim.world).CollectOccupied(new PointCm(100, 100, 100), new PointCm(100, 100, -100), spans);
        Require(spans.Depth(200) == 100, "terrain crossing");
        OrderedHit(0);
        OrderedHit(3000);
        foreach (float yaw in new[] { 0f, MathF.PI, MathF.PI / 2 })
            foreach (int frag in new[] { 0, 24000 })
                PartialCover(yaw, frag);
        ElevationBoundary();
        Require(Layout(false).AsSpan().SequenceEqual(Layout(true)), "exhaustive reverse hash");
    }

    static void OrderedHit(int heightMm)
    {
        var sim = GameplaySim.Flat(400, 400, 1234, 2);
        int shooter = sim.Spawn(new SpawnArgs { x = 100, z = 100, hp = 100000, topY = 2, radius = .5f, indirectRange = 200 });
        int target = sim.Spawn(new SpawnArgs { x = 200, z = 100, hp = 100000, topY = 2, radius = .5f });
        sim.world.InstallIndirectWeapon(shooter, 0, new IndirectWeaponSettings
        {
            RangeMm = 5600000, RapidMs = 2000, HighArc = true, BurstHeightMm = heightMm,
            ExponentQ30 = SimFixed.OneQ30, AspectQ30 = SimFixed.OneQ30,
            LethalUm = 7000000, CasualtyUm = 34000000, BlastMhp = 3000, FragMhp = 24000
        }, 1);
        sim.Order(shooter, UnitOrder.AttackGround, 200, 100);
        int changed = 0;
        for (int i = 1; i < 110; i++)
        {
            int hp = sim.View.HP(target);
            sim.Step();
            if (sim.View.HP(target) == hp) continue;
            Require(sim.View.IsKneeling(target), "one-meter kneeling box");
            changed++;
            Require(sim.world.IndirectImpacts.Count == 1 && sim.world.IndirectImpacts[0].ImpactHeightMm == heightMm, "height");
        }
        uint seed = SimXorShift.MixSeed(SimXorShift.MixSeed(1234u ^ 1u) ^ (uint)target);
        int expected = new ExplosionEquations(700, 3400, 3000, 24000)
            .ResolveMhp(heightMm == 0 ? 0 : 200, 10000, new int[9], 0, false, heightMm > 0, 0, 0, seed);
        Require(changed == 1 && sim.world.IndirectImpactCount == 1 && sim.View.HP(target) == 100000 - expected, "friendly hit");
        Console.WriteLine($"Live explosions passed. Seed 1234, heightMm={heightMm}, one friendly hit, damageMhp={expected}");
    }

    static void ElevationBoundary()
    {
        // An epicenter exactly at the roof must not receive the elevation bonus.
        foreach (int height in new[] { 200, 201 })
        foreach (int dz in new[] { 0, 1 })
        {
            var sim = GameplaySim.Flat(400, 400, 1234, 1);
            int id = sim.Spawn(new SpawnArgs { x = 100, z = 100, radius = .5f, topY = height / 100f, hp = 100000 });
            var scene = new Simulation.ExplosionScene(sim.world, sim.map);
            var eq = new ExplosionEquations(500, 1000, 0, 24000);
            scene.Resolve(new PointCm(10000, 10000, height + dz), eq, 1, .1f, false);
            uint seed = SimXorShift.MixSeed(SimXorShift.MixSeed(1234u ^ 1u) ^ (uint)id);
            int expected = eq.ResolveMhp(dz, 10000, new int[9], 0, false, dz > 0, 0, 0, seed);
            Require(expected > 0 && sim.View.HP(id) == 100000 - expected, "roof boundary " + dz);
        }
    }

    static void PartialCover(float yaw, int frag)
    {
        // At 4.5 m to the face, the three left-hand sample rays cross the
        // overlapping slabs. Their merged axial depth is 50 cm.
        var sim = GameplaySim.Flat(400, 400, 1234, 1);
        int id = sim.Spawn(new SpawnArgs { x = 100, z = 106, radius = 1.5f, topY = 3, hp = 100000,
            hitboxWidth = 3, hitboxLength = 3, yaw = yaw, armorMin = .5f, armorMax = .9f });
        sim.world.SetBuildingRayBox(new Occluder(1, new PointCm(9800, 10200, 0),
            new PointCm(9980, 10240, 300), SurfaceFlags.BlocksRays));
        sim.world.SetBuildingRayBox(new Occluder(2, new PointCm(9800, 10220, 0),
            new PointCm(9980, 10250, 300), SurfaceFlags.BlocksRays));
        var scene = new Simulation.ExplosionScene(sim.world, sim.map);
        var eq = new ExplosionEquations(500, 1000, 16000, frag);
        scene.Resolve(new PointCm(10000, 10000, 150), eq, 1, .1f, false);
        uint seed = SimXorShift.MixSeed(SimXorShift.MixSeed(1234u ^ 1u) ^ (uint)id);
        int[] depths = { 52, 51, 52, 0, 0, 0, 0, 0, 0 };
        bool front = yaw == MathF.PI;
        int expected = eq.ResolveMhp(450, 90000, depths, front ? 511 : 0, front, false, 0, 0, seed);
        Require(scene.Rays == 9 && sim.View.HP(id) == 100000 - expected,
            $"partial cover yaw {yaw}, frag {frag}, expected {expected}, got {100000 - sim.View.HP(id)}");
    }

    static byte[] Layout(bool exhaustive)
    {
        var sim = GameplaySim.Flat(400, 400, 1234, 16);
        int id = sim.Spawn(new SpawnArgs { x = 103, z = 100, radius = .5f, hitboxWidth = 2, hitboxLength = 4,
            yaw = MathF.PI / 2, topY = 2, hp = 100000 });
        for (int n = 0; n < 10; n++)
            sim.Spawn(new SpawnArgs { x = 102 + n, z = 98 - n, radius = .5f, topY = 2, hp = 100000 });
        sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9900, 10100, 0),
            new PointCm(10100, 15000, 300), SurfaceFlags.BlocksRays), 100000, 0, 0);
        sim.world.RegisterGameplayBuilding(new Occluder(8, new PointCm(10020, 9900, 0),
            new PointCm(10070, 10100, 100), SurfaceFlags.BlocksRays), 1, 0, 0);
        var scene = new Simulation.ExplosionScene(sim.world, sim.map) { Exhaustive = exhaustive, Reverse = exhaustive };
        scene.Resolve(new PointCm(10000, 10000, 50), new ExplosionEquations(100, 300, 9000, 20000), 1, .1f, false);
        Require(sim.world.BuildingHealthMhp(7) < 100000 && sim.world.BuildingHealthMhp(8) == 0, "closest wall and destruction");
        Require(sim.View.HP(id) < 100000 && scene.Rays >= 9 && scene.Tests > 0, "rotated target and cover");
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        var hash = sim.world.ComputeStateHash();
        Require(hash.AsSpan().SequenceEqual(restored.ComputeStateHash()), "building checkpoint");
        bytes.Position = 0;
        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) writer.Write(0x47504C01u);
        bytes.Position = 0;
        try
        {
            Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
            throw new InvalidOperationException("Accepted pre-migration gameplay settings.");
        }
        catch (InvalidDataException) { }
        return hash;
    }
}
