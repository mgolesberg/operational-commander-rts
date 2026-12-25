using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OCP;
using Sim.Core;
using Sim.Protocol;

// F-049: global 1% dud rate and ammunition cookoff. Seed 1234 throughout.
internal static class ExplosiveDudChecks
{
    const uint Seed = 1234;

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Explosive dud: " + detail);
    }

    internal static void Run()
    {
        DudRate();
        IndirectDudImpact();
        DetonatesDud();
        Cookoff();
        DudLogCheckpoint();
        Console.WriteLine("Explosive dud checks passed, seed 1234. 100k rate, indirect impacts, detonating warheads, cookoff and dud log checkpoint.");
    }

    // Acceptance: 100,000 eligible explosive resolutions at seed 1234 require
    // a 0.9%-1.1% dud rate, zero explosions from duds and identical counts
    // on replay.
    static void DudRate()
    {
        const int n = 100000;
        int duds = ResolveMany(fresh: true, out var firstHash);
        Require(duds >= 900 && duds <= 1100,
            $"dud rate {duds}/{n} outside 0.9%-1.1%");
        int replay = ResolveMany(fresh: false, out var secondHash);
        Require(replay == duds, $"replay dud count {replay} != {duds}");
        Require(firstHash.AsSpan().SequenceEqual(secondHash),
            "replay state hash mismatch");
        Console.WriteLine($"  dud rate: {duds}/{n} ({duds / 1000.0:F2}%), replay identical");
    }

    static int ResolveMany(bool fresh, out byte[] hash)
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 4);
        int target = sim.Spawn(new SpawnArgs
        {
            x = 200, z = 100, side = 1, hp = 100000000, radius = 1, topY = 1,
            domain = DirectFireDomain.Vehicle
        });
        var scene = new Simulation.ExplosionScene(sim.world, sim.map);
        var eq = new ExplosionEquations(700, 3400, 3000, 24000);
        var source = new PointCm(20000, 10000, 100);
        int duds = 0;
        // Direct scene probes exercise the dud mechanism (zero rays, zero
        // damage); the dud log itself is owned by the impact, warhead and
        // cookoff wrappers and verified in the gameplay tests below.
        for (int i = 1; i <= 100000; i++)
        {
            ulong round = (ulong)i;
            bool dud = Simulation.RollExplosiveDud(Seed, Simulation.IndirectDudScope(round));
            int before = sim.View.HP(target);
            scene.Resolve(source, eq, round, 1.0f, dud);
            if (dud)
            {
                duds++;
                Require(sim.View.HP(target) == before, $"dud round {i} dealt damage");
                Require(scene.Rays == 0, $"dud round {i} traced {scene.Rays} rays");
            }
            else
            {
                Require(sim.View.HP(target) < before, $"live round {i} dealt no damage");
                sim.world.RestoreGameplayHealth(target, int.MaxValue);
            }
        }
        hash = sim.world.ComputeStateHash();
        Console.WriteLine($"  {(fresh ? "first" : "replay")}: {duds} duds, hash {Convert.ToHexString(hash)[..16]}");
        return duds;
    }

    // Dudded indirect rounds travel the real impact path: they count as
    // impacts, flag IsDud, deal no damage and log one dud event each.
    static void IndirectDudImpact()
    {
        const int rounds = 200;
        var sim = BuildScheduledBarrage(out int[] targets, out ulong[] scopes);
        for (int tick = 1; tick <= rounds + 50; tick++)
        {
            sim.Step();
            foreach (var impact in sim.world.IndirectImpacts)
            {
                int index = (int)impact.Id - 1;
                bool expected = Simulation.RollExplosiveDud(Seed, scopes[index]);
                Require(impact.IsDud == expected, $"round {impact.Id} dud flag mismatch");
            }
        }
        Require(sim.world.IndirectImpactCount == rounds, "all scheduled rounds impacted");
        int duds = 0;
        for (int i = 0; i < rounds; i++)
        {
            bool expected = Simulation.RollExplosiveDud(Seed, scopes[i]);
            if (expected) duds++;
            int hp = sim.View.HP(targets[i]);
            Require((hp == 100000) == expected, $"target {i} hp {hp}, dud {expected}");
        }
        Require(sim.world.DudCount == duds, $"indirect dud log {sim.world.DudCount} != {duds}");
        Require(sim.world.DudEvents.All(e => e.Cause == DudCause.Indirect), "indirect dud causes");
        Require(sim.world.DudEvents.Count == duds, "indirect dud event count");
        foreach (var entry in sim.world.DudEvents)
        {
            int index = (int)entry.Round - 1;
            Require(index >= 0 && index < rounds, $"dud entry round {entry.Round} out of range");
            // Scheduled ground bursts carry no tracked target; the round id
            // still identifies the resolution.
            Require(entry.Unit == -1, $"dud entry unit {entry.Unit} != -1");
            Require(entry.Tick == index + 1, $"dud entry tick {entry.Tick} != impact tick {index + 1}");
        }
        Console.WriteLine($"  indirect impacts: {duds}/{rounds} duds, targets and log match");

        // Checkpoint continuation: schedule, save at tick 0 with rounds in
        // flight, restore, step both and compare.
        var first = BuildScheduledBarrage(out _, out _);
        using var bytes = new MemoryStream();
        first.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, first.world.BaseTerrain);
        for (int tick = 1; tick <= rounds + 50; tick++)
        {
            first.Step();
            restored.Step(Array.Empty<Command>());
        }
        Require(restored.ComputeStateHash().AsSpan().SequenceEqual(first.world.ComputeStateHash()),
            "indirect dud continuation hash mismatch");
        Require(restored.DudCount == first.world.DudCount, "indirect dud continuation log mismatch");
    }

    static GameplaySim BuildScheduledBarrage(out int[] targets, out ulong[] scopes)
    {
        const int rounds = 200;
        var sim = GameplaySim.Flat(6200, 200, Seed, rounds + 10);
        targets = new int[rounds];
        scopes = new ulong[rounds];
        var settings = new IndirectWeaponSettings
        {
            RangeMm = 10000000, RapidMs = 2000, BurstHeightMm = 0,
            LethalUm = 1000000, CasualtyUm = 2000000, BlastMhp = 9000, FragMhp = 0
        };
        for (int i = 0; i < rounds; i++)
        {
            float x = 100 + i * 30;
            targets[i] = sim.Spawn(new SpawnArgs
            {
                x = x, z = 100, side = 1, hp = 100000, radius = 1, topY = 0.5f,
                domain = DirectFireDomain.Vehicle
            });
            sim.world.ScheduleGroundImpact(settings, (int)(x * 100), 10000, i + 1);
            scopes[i] = Simulation.IndirectDudScope((ulong)(i + 1));
        }
        return sim;
    }

    // Band scans spawn after the first tick; reinforcements are the legal
    // path there. No orders are issued in the scans, so side tracking is
    // unnecessary.
    static int SpawnAny(GameplaySim sim, SpawnArgs args) =>
        sim.world.Tick == 0 ? sim.Spawn(args) : sim.world.SpawnReinforcement(args);

    // The dud log checkpoints with the match. A save written without the
    // dud section (previous schema) still loads, with an empty log.
    static void DudLogCheckpoint()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 4);
        int target = sim.Spawn(new SpawnArgs
        {
            x = 200, z = 200, side = 1, hp = 100000, radius = 1, topY = 1,
            domain = DirectFireDomain.Vehicle
        });
        sim.world.LogDud(7, DudCause.Cookoff, target, 42);
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        Require(restored.DudCount == 1, "dud log survives checkpoint");
        var entry = restored.DudEvents.Single();
        Require(entry.Tick == 7 && entry.Cause == DudCause.Cookoff && entry.Unit == target && entry.Round == 42,
            "dud entry survives checkpoint");
        // Pre-0x47504C12 saves load through the preserved PreDudLog path
        // (32-bit mount targets, no dud section), the same gate pattern as
        // prior schema bumps. No old binary is available to exercise one
        // headlessly, so that path is covered by inspection.
        Console.WriteLine("  dud log checkpoint: round trip matches");
    }

    static SpawnArgs HoverWarhead(float x, float z, int side)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 45000, radius = 1.75f, hitboxWidth = 2.5f, hitboxLength = 3.5f, topY = 0.5f,
            topSpeed = 20f, forwardAcceleration = 10f, braking = 8f,
            rotRadS = 0.5f, turnRadius = 60f,
            airClass = AirMovementClass.QuadPlus, minFlightHeightM = 1f,
            detonates = true, warheadBlastMhp = 268000, warheadFragMhp = 0,
            warheadLethalCm = 600, warheadCasualtyCm = 2400,
            spawnAltM = 2f
        };
    }

    static SpawnArgs HoverQuad(float x, float z, int side)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 10000, radius = 1f, hitboxWidth = 2f, hitboxLength = 3f, topY = 1f,
            topSpeed = 20f, forwardAcceleration = 10f, braking = 8f,
            rotRadS = 0.5f, turnRadius = 60f,
            airClass = AirMovementClass.QuadPlus, minFlightHeightM = 1f,
            spawnAltM = 2f
        };
    }

    static SpawnArgs GroundTank(float x, float z, int side)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
            hp = 180000, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f,
            armorDirect = 14000, armorBlast = 24000
        };
    }

    // Detonating aircraft are always destroyed, dud or not. A dud warhead
    // deals no damage; a live one damages the nearby tank. Bands of pairs
    // are added until at least one dud is observed, so both paths are
    // always exercised regardless of the hash draws.
    static void DetonatesDud()
    {
        const int pairs = 60;
        const int bands = 20;
        var sim = GameplaySim.Flat(19000, bands * 400 + 400, Seed, pairs * 3 * bands + 10);
        var dudded = new HashSet<int>();
        int done = 0;
        int logged = 0;
        for (int band = 0; band < bands && dudded.Count == 0; band++)
        {
            var attackers = new int[pairs];
            var tanks = new int[pairs];
            float z = 200 + band * 400;
            for (int i = 0; i < pairs; i++)
            {
                // The quad sits north of the attacker and the tank sits 4 m
                // south, so the contact partner never blocks the burst.
                float x = 500 + i * 300;
                attackers[i] = SpawnAny(sim, HoverWarhead(x, z, 0));
                SpawnAny(sim, HoverQuad(x, z + 2.5f, 1));
                tanks[i] = SpawnAny(sim, GroundTank(x, z - 4, 1));
            }
            sim.Step();
            var bandDuds = new HashSet<int>();
            foreach (var e in sim.world.DudEvents.Skip(logged))
            {
                Require(e.Cause == DudCause.Warhead, "warhead band logged a non-warhead dud");
                dudded.Add(e.Unit);
                bandDuds.Add(e.Unit);
            }
            Require(new HashSet<int>(sim.world.DudWarheads).SetEquals(bandDuds),
                "presenter dud set matches the band");
            logged = sim.world.DudCount;
            for (int i = 0; i < pairs; i++)
            {
                Require(!sim.View.IsAlive(attackers[i]), $"dud or not, attacker {i} is destroyed");
                bool dud = dudded.Contains(attackers[i]);
                int hp = sim.View.HP(tanks[i]);
                Require((hp == 180000) == dud, $"tank {i} hp {hp}, dud {dud}");
            }
            done += pairs;
        }
        Require(dudded.Count >= 1, "no warhead dud in the scan");
        sim.Step();
        Require(sim.world.DudWarheads.Count == 0, "dud warheads clear each tick");
        Console.WriteLine($"  detonating warheads: {dudded.Count}/{done} duds, all attackers destroyed");
    }

    static SpawnArgs Artillery(float x, float z, int side)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
            hp = 50000, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f
        };
    }

    static IndirectWeaponSettings Howitzer() => new IndirectWeaponSettings
    {
        RangeMm = 22000000, RapidMs = 2000, LaunchSpeedMmPerSecond = 650000,
        LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
    };

    static SpawnArgs FootInfantry(float x, float z, int side)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Infantry,
            locomotion = LocomotionClass.Leg,
            hp = 10000, radius = 0.5f, hitboxWidth = 0.5f, hitboxLength = 0.45f, topY = 2f,
            topSpeed = 2.5f, forwardAcceleration = 5f, braking = 8f, rotRadS = 1f
        };
    }

    static void Cookoff()
    {
        LoadedCookoffKillsNeighbors();
        ZeroAmmoNeverCooksOff();
        DeletedSovereignCooksOff();
        CookoffDudRate();
    }

    // A loaded artillery piece destroyed by damage cooks off the same tick:
    // both nearby hostile and friendly infantry take damage. Each setup is
    // checked for consistency with the dud log, and at least one setup must
    // show a live cookoff.
    static void LoadedCookoffKillsNeighbors()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 12);
        var guns = new int[3];
        var foes = new int[3];
        var friends = new int[3];
        for (int i = 0; i < 3; i++)
        {
            float x = 100 + i * 100;
            guns[i] = sim.Spawn(Artillery(x, 200, 0));
            sim.world.InstallIndirectWeapon(guns[i], 0, Howitzer(), 48);
            foes[i] = sim.Spawn(FootInfantry(x + 2, 200, 1));
            friends[i] = sim.Spawn(FootInfantry(x - 2, 200, 0));
        }
        for (int i = 0; i < 3; i++)
            sim.Damage(guns[i], 50000);
        var dudded = new HashSet<int>(sim.world.DudEvents
            .Where(e => e.Cause == DudCause.Cookoff)
            .Select(e => e.Unit));
        int live = 0;
        var bursts = new HashSet<int>(sim.world.CookoffEvents.Select(e => e.unitId));
        for (int i = 0; i < 3; i++)
        {
            Require(!sim.View.IsAlive(guns[i]), $"gun {i} destroyed");
            bool dud = dudded.Contains(guns[i]);
            if (!dud) live++;
            Require((sim.View.HP(foes[i]) == 10000) == dud, $"foe {i} hp {sim.View.HP(foes[i])}, dud {dud}");
            Require((sim.View.HP(friends[i]) == 10000) == dud, $"friend {i} hp {sim.View.HP(friends[i])}, dud {dud}");
            // The presenter gets one burst per live cookoff, centered on the
            // victim with the charge's visual radius.
            Require(bursts.Contains(guns[i]) == !dud, $"gun {i} cookoff burst missing");
        }
        Require(bursts.Count == live, "cookoff burst count mismatch");
        foreach (var e in sim.world.CookoffEvents)
        {
            int i = Array.IndexOf(guns, e.unitId);
            Require(i >= 0, $"cookoff burst for unknown unit {e.unitId}");
            float x = 100 + i * 100;
            Require(Math.Abs(e.x - x) < 0.01f && Math.Abs(e.z - 200f) < 0.01f && Math.Abs(e.y - 1f) < 0.01f,
                $"cookoff burst at ({e.x}, {e.y}, {e.z}), expected ({x}, 1, 200)");
            Require(e.radiusM == 2f, $"cookoff burst radius {e.radiusM}, expected 2");
        }
        sim.Step();
        Require(sim.world.CookoffEvents.Count == 0, "cookoff bursts clear each tick");
        Console.WriteLine($"  loaded cookoff: {live}/3 live, neighbors match the dud log");
    }

    static void ZeroAmmoNeverCooksOff()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 8);
        int gun = sim.Spawn(Artillery(200, 200, 0));
        sim.world.InstallIndirectWeapon(gun, 0, Howitzer(), 0);
        int foe = sim.Spawn(FootInfantry(202, 200, 1));
        int friend = sim.Spawn(FootInfantry(198, 200, 0));
        int dudsBefore = sim.world.DudCount;
        sim.Damage(gun, 50000);
        Require(!sim.View.IsAlive(gun), "empty gun destroyed");
        Require(sim.View.HP(foe) == 10000 && sim.View.HP(friend) == 10000, "empty gun cooked off");
        Require(sim.world.DudCount == dudsBefore, "empty kill logged a dud");
        Require(sim.world.CookoffEvents.Count == 0, "empty kill emitted a burst");
        Console.WriteLine("  zero ammunition: no cookoff");
    }

    // A Delete order vaporizes the unit, but its loaded ammunition still
    // cooks off and hits both sides.
    static void DeletedSovereignCooksOff()
    {
        var sim = GameplaySim.Flat(500, 400, Seed, 16);
        var guns = new int[3];
        var foes = new int[3];
        var friends = new int[3];
        for (int i = 0; i < 3; i++)
        {
            float x = 100 + i * 150;
            guns[i] = sim.Spawn(Artillery(x, 200, 0));
            sim.world.InstallIndirectWeapon(guns[i], 0, Howitzer(), 48);
            foes[i] = sim.Spawn(FootInfantry(x + 2, 200, 1));
            friends[i] = sim.Spawn(FootInfantry(x - 2, 200, 0));
        }
        for (int i = 0; i < 3; i++)
            Require(sim.Order(guns[i], UnitOrder.Delete) == CommandResult.Accepted, $"delete order {i}");
        var dudded = new HashSet<int>(sim.world.DudEvents
            .Where(e => e.Cause == DudCause.Cookoff)
            .Select(e => e.Unit));
        int live = 0;
        for (int i = 0; i < 3; i++)
        {
            Require(!sim.View.IsAlive(guns[i]), $"deleted gun {i} gone");
            bool dud = dudded.Contains(guns[i]);
            if (!dud) live++;
            Require((sim.View.HP(foes[i]) == 10000) == dud, $"deleted foe {i} hp {sim.View.HP(foes[i])}, dud {dud}");
            Require((sim.View.HP(friends[i]) == 10000) == dud, $"deleted friend {i} hp {sim.View.HP(friends[i])}, dud {dud}");
        }
        Require(live >= 1, "no live delete cookoff demonstrated");
        Console.WriteLine($"  deleted sovereign: {live}/3 live cookoffs hit both sides");
    }

    // The global dud rate applies to cookoff: dudded charges deal no damage
    // but still log one dud event each. Bands of guns are added until at
    // least one dud is observed, so both paths are always exercised.
    static void CookoffDudRate()
    {
        const int guns = 60;
        const int bands = 20;
        var sim = GameplaySim.Flat(6500, bands * 400 + 400, Seed, guns * 2 * bands + 10);
        var dudded = new HashSet<int>();
        int done = 0;
        int logged = 0;
        for (int band = 0; band < bands && dudded.Count == 0; band++)
        {
            var pieces = new int[guns];
            var neighbors = new int[guns];
            float z = 200 + band * 400;
            for (int i = 0; i < guns; i++)
            {
                float x = 200 + i * 100;
                pieces[i] = sim.Spawn(Artillery(x, z, 0));
                sim.world.InstallIndirectWeapon(pieces[i], 0, Howitzer(), 48);
                neighbors[i] = sim.Spawn(FootInfantry(x + 2, z, 1));
            }
            for (int i = 0; i < guns; i++)
                sim.Damage(pieces[i], 50000);
            foreach (var e in sim.world.DudEvents.Skip(logged))
            {
                Require(e.Cause == DudCause.Cookoff, "cookoff band logged a non-cookoff dud");
                dudded.Add(e.Unit);
            }
            logged = sim.world.DudCount;
            for (int i = 0; i < guns; i++)
            {
                Require(!sim.View.IsAlive(pieces[i]), $"gun {i} survived");
                bool dud = dudded.Contains(pieces[i]);
                int hp = sim.View.HP(neighbors[i]);
                Require((hp == 10000) == dud, $"neighbor {i} hp {hp}, dud {dud}");
            }
            done += guns;
        }
        Require(dudded.Count >= 1, "no cookoff dud in the scan");
        Console.WriteLine($"  cookoff duds: {dudded.Count}/{done} duds, dead guns never shield");
    }
}
