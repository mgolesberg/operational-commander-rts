using System;
using System.Collections.Generic;
using System.IO;
using OCP;
using Sim.Core;
using Sim.Protocol;

internal static class CrucibleAssaultChecks
{
    const uint Seed = 1234;
    const int Health = 1000000;

    static SlotArgs Rifle(float range = 200f) => new SlotArgs
    {
        damage = 29000, period = .1f, maxRange = range, sigma = 0f,
        traverseHalfRad = MathF.PI, traverseRadS = 10f
    };

    static SpawnArgs Grunt(float x, float z, int side, float ceiling = 0f,
        DirectFireDomain domain = DirectFireDomain.Infantry) => new SpawnArgs
    {
        x = x, z = z, yaw = MathF.PI, side = side, domain = domain,
        hp = Health, radius = .5f, topY = 2f, locomotion = LocomotionClass.Leg,
        topSpeed = 2.5f, forwardAcceleration = 1.25f, braking = 8f, rotRadS = 10f,
        slots = new[] { Rifle() }, maxTargetZ = ceiling
    };

    static IndirectWeaponSettings MortarSettings() => new IndirectWeaponSettings
    {
        RangeMm = 7240000, RapidMs = 2000L, LaunchSpeedMmPerSecond = 250000,
        ExplosiveYieldGrams = 950, HighArc = true, ExponentQ30 = SimFixed.OneQ30,
        LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
    };

    // Unarmed damage sponge: still a valid acquisition target, but it never
    // shoots back, so the shooter under test survives the whole fixture.
    static SpawnArgs Sponge(float x, float z, int side)
    {
        var args = Grunt(x, z, side);
        args.slots = new SlotArgs[0];
        return args;
    }

    internal static void Run()
    {
        DirectFireCeiling();
        ExplicitOrdersBypassCeiling();
        IndirectFireCeiling();
        CeilingCheckpointContinuation();
        DeploymentShape();
        ReinforcementSpawns();
        GroundReinforcementReusesAircraftSlot();
        StagingAreaSilence();
        SpawnMarchSurvival();
        MapFileParse();
        TrenchCarveAndPatches();
        Console.WriteLine("Crucible assault checks passed at seed 1234. Direct/indirect ceilings, explicit bypass, " +
            "checkpoint continuation, deployment shape, reinforcement spawns, staging-area silence, " +
            "spawn-march survival, map parse, and 1 m slit carve plus patches.");
    }

    // A gated Idle shooter engages the farther in-zone target while the
    // closer out-of-zone decoy is untouched; the ungated twin prefers the
    // closer decoy, proving the fixture is not vacuous.
    static void DirectFireCeiling()
    {
        var gated = GameplaySim.Flat(400, 400, Seed, 3);
        int shooter = gated.Spawn(Grunt(60.5f, 60.5f, 0, ceiling: 80f));
        int north = gated.Spawn(Sponge(60.5f, 20.5f, 1));
        int south = gated.Spawn(Sponge(60.5f, 90.5f, 1));
        gated.Step(1 + 4 * SimMath.TickRate);
        Require(gated.View.HP(north) < Health, "gated shooter hits the in-zone target");
        Require(gated.View.HP(south) == Health, "gated shooter ignores the closer out-of-zone decoy");

        var open = GameplaySim.Flat(400, 400, Seed, 3);
        int shooter2 = open.Spawn(Grunt(60.5f, 60.5f, 0));
        int north2 = open.Spawn(Sponge(60.5f, 20.5f, 1));
        int south2 = open.Spawn(Sponge(60.5f, 90.5f, 1));
        open.Step(1 + 4 * SimMath.TickRate);
        Require(open.View.HP(south2) < Health, "ungated shooter prefers the closer decoy");
        Require(open.View.HP(north2) == Health, "ungated shooter leaves the farther target alone");
        Console.WriteLine($"  direct ceiling: gated north hp={gated.View.HP(north)} south untouched; " +
            $"ungated south hp={open.View.HP(south2)} north untouched.");
    }

    // Explicit orders are the user override: a gated unit ordered to Chase
    // an out-of-zone target engages it.
    static void ExplicitOrdersBypassCeiling()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 2);
        int shooter = sim.Spawn(Grunt(60.5f, 60.5f, 0, ceiling: 80f));
        int south = sim.Spawn(Sponge(60.5f, 90.5f, 1));
        Require(sim.Order(shooter, UnitOrder.Chase, target: south) == CommandResult.Accepted, "chase order accepted");
        sim.Step(30);
        Require(sim.View.HP(south) < Health, "explicit chase bypasses the ceiling");
        Console.WriteLine($"  explicit bypass: chased south hp={sim.View.HP(south)}.");
    }

    // Idle indirect auto-fire only launches at in-zone targets: every impact
    // lands north of the ceiling and only the northern target takes damage.
    static void IndirectFireCeiling()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 3);
        var mortar = Grunt(60.5f, 60.5f, 0, ceiling: 80f);
        mortar.slots = new SlotArgs[0];
        mortar.indirectRange = 5000f;
        mortar.engageMode = EngageMode.AnyTarget;
        mortar.autoEngageDistance = AutoEngageDistance.Full;
        int gun = sim.Spawn(mortar);
        int north = sim.Spawn(Sponge(60.5f, 20.5f, 1));
        int south = sim.Spawn(Sponge(60.5f, 90.5f, 1));
        sim.world.InstallIndirectWeapon(gun, 0, new IndirectWeaponSettings
        {
            RangeMm = 5600000, RapidMs = 2000L, LaunchSpeedMmPerSecond = 250000,
            ExplosiveYieldGrams = 950, HighArc = true, ExponentQ30 = SimFixed.OneQ30,
            LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
        }, 10);
        for (int i = 0; i < 100; i++)
        {
            sim.Step();
            foreach (var launch in sim.world.IndirectLaunches)
                Require(launch.Impact.Y / 1000.0 < 80.0, "every mortar impact lands north of the ceiling");
        }
        int launches = sim.world.IndirectLaunchCount;
        Require(launches == 3, "gated mortar launches on all three idle checks");
        Require(sim.View.HP(north) < Health, "in-zone target takes indirect damage");
        Require(sim.View.HP(south) == Health, "out-of-zone decoy takes no indirect damage");
        Console.WriteLine($"  indirect ceiling: {sim.world.IndirectLaunchCount} launches, " +
            $"north hp={sim.View.HP(north)}, south untouched.");
    }

    // The ceiling survives a checkpoint round trip with identical continuation.
    static void CeilingCheckpointContinuation()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 3);
        sim.Spawn(Grunt(60.5f, 60.5f, 0, ceiling: 80f));
        int north = sim.Spawn(Sponge(60.5f, 20.5f, 1));
        int south = sim.Spawn(Sponge(60.5f, 90.5f, 1));
        sim.Step(5);
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        for (int i = 0; i < 4 * SimMath.TickRate; i++)
        {
            sim.Step();
            restored.Step(Array.Empty<Command>());
        }
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()),
            "ceiling checkpoint continuation");
        Require(restored.Gameplay.HP(north) < Health && restored.Gameplay.HP(south) == Health,
            "restored ceiling still gates");
        Console.WriteLine("  checkpoint continuation: hashes match, restored gate holds.");
    }

    // The full assault roster: exact counts, trench occupancy, zone bounds,
    // ceilings on the right kinds, unique cells, and the spawn/rally march.
    static void DeploymentShape()
    {
        var spawns = new List<CrucibleAssaultPlan.Spawn>();
        CrucibleAssaultPlan.Deploy(Seed, 0, spawns.Add);
        Require(spawns.Count == CrucibleAssaultPlan.HostileTotal, "roster matches HostileTotal");
        Require(CrucibleAssaultPlan.TrenchInfantryPerLine == 70, "70 trench infantry per line");
        Require(CrucibleAssaultPlan.HostileTotal == 550, "550 hostiles plus spawn headroom");
        Require(CrucibleAssaultPlan.Capacity == 806, "capacity covers roster plus headroom");
        var kinds = new Dictionary<CrucibleAssaultPlan.UnitKind, int>();
        var cells = new HashSet<(int, int)>();
        foreach (var s in spawns)
        {
            kinds.TryGetValue(s.Kind, out int n);
            kinds[s.Kind] = n + 1;
            Require(s.Side == 1, "every assault unit is hostile");
            Require(s.X >= 0f && s.X < 10000f && s.Z >= 0f && s.Z < 10000f, "deployment inside the map");
            Require(cells.Add(((int)s.X / 5, (int)s.Z / 5)), "unique deployment cells");
            bool artillery = s.Kind == CrucibleAssaultPlan.UnitKind.Mortar || s.Kind == CrucibleAssaultPlan.UnitKind.Sovereign;
            Require(artillery
                ? s.EngageModeOverride == EngageMode.AnyTarget && s.EngageDistance == AutoEngageDistance.Full
                : !s.EngageModeOverride.HasValue, "only hostile artillery receives Fire at Will at full range");
            switch (s.Kind)
            {
                case CrucibleAssaultPlan.UnitKind.TrenchInfantry:
                    Require(Math.Abs(s.Z - 999.5f) < 0.01f || Math.Abs(s.Z - 2999.5f) < 0.01f ||
                        Math.Abs(s.Z - 4999.5f) < 0.01f, "trench infantry sits in the 1 m slit");
                    Require(s.X >= 10000f * 5f / 12f && s.X < 10000f * 7f / 12f, "trench infantry holds only the middle sixth");
                    Require(s.MaxTargetZ == 0f, "trench infantry ungated");
                    break;
                case CrucibleAssaultPlan.UnitKind.Mortar:
                    Require(s.Z >= 300f && s.Z <= 2400f && s.MaxTargetZ == 5500f, "mortars in the north quarter with the 5.5 km ceiling");
                    Require(s.X >= 10000f / 3f && s.X < 20000f / 3f, "mortars hold the central third");
                    break;
                case CrucibleAssaultPlan.UnitKind.Sovereign:
                    double dx = s.X - 5000.0, dz = s.Z - 5000.0;
                    double r = Math.Sqrt(dx * dx + dz * dz);
                    Require(r > 4919.0 && r < 4921.0 && s.MaxTargetZ == 3500f, "sovereigns on the north rim with the 3.5 km ceiling");
                    Require(s.X >= 3400f && s.X <= 6600f, "sovereigns hold the central third");
                    break;
                default:
                    Require(s.Z >= 100f && s.Z < 5000f && s.MaxTargetZ == 0f, "armor and infantry hold the north half ungated");
                    Require(s.X >= 10000f / 3f && s.X < 20000f / 3f, "armor and infantry hold the central third");
                    break;
            }
        }
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.TrenchInfantry) == 210, "210 trench infantry");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.Infantry) == 250, "250 north-half infantry");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.BigBrother) == 10, "10 big brothers");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.Buggy) == 50, "50 buggies");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.IronCurtain) == 20, "20 iron curtains");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.Mortar) == 6, "6 mortars");
        Require(Count(kinds, CrucibleAssaultPlan.UnitKind.Sovereign) == 4, "4 sovereigns");
        Require(CrucibleAssaultPlan.SpawnX == 5000f && CrucibleAssaultPlan.SpawnZ == 9400f, "south spawn point");
        Require(CrucibleAssaultPlan.RallyX == 5000f && CrucibleAssaultPlan.RallyZ == 7400f, "rally 2 km north of spawn");
        Console.WriteLine($"  deployment: {spawns.Count} hostiles, unique cells, zones and ceilings hold.");
    }

    static int Count(Dictionary<CrucibleAssaultPlan.UnitKind, int> kinds, CrucibleAssaultPlan.UnitKind kind) =>
        kinds.TryGetValue(kind, out int n) ? n : 0;

    // The despawn report: friendlies spawned exactly like the assault buttons
    // (south lip, quiet move 2 km north) must sit untouched at staging, and
    // any first blood must come from inside a shooter's real envelope.
    static void SpawnMarchSurvival()
    {
        string path = Path.Combine("Assets", "_Project", "Data", "Maps", "Resources", "OcpMaps", "CrucibleAssault.txt");
        var world = CrucibleAssaultPlan.BuildWorld(AuthoredMap.Parse(File.ReadAllText(path)), Seed,
            CrucibleAssaultPlan.Capacity, out var built);
        world.InitializeGameplay(new SimTerrainQueries(world, 10000, 10000, built));
        var match = new MatchRunner(world);
        var kinds = new Dictionary<int, CrucibleAssaultPlan.UnitKind>();
        var spawns = new List<CrucibleAssaultPlan.Spawn>();
        CrucibleAssaultPlan.Deploy(Seed, 0, spawns.Add);
        foreach (var s in spawns)
        {
            var args = Grunt(s.X, s.Z, s.Side, s.MaxTargetZ);
            if (s.Kind == CrucibleAssaultPlan.UnitKind.Buggy)
                args.slots = new[] { Rifle(3000f) };
            else if (s.Kind == CrucibleAssaultPlan.UnitKind.IronCurtain)
                args.slots = new[] { Rifle(4000f) };
            else if (s.Kind == CrucibleAssaultPlan.UnitKind.Mortar)
            {
                args.slots = new SlotArgs[0];
                args.indirectRange = 7240f;
                args.engageMode = s.EngageModeOverride ?? EngageMode.ExplicitOnly;
                args.autoEngageDistance = s.EngageDistance;
            }
            int id = world.SpawnGameplayUnit(args);
            kinds[id] = s.Kind;
            match.IssueOrder(id, UnitOrder.Idle);
            if (s.Kind == CrucibleAssaultPlan.UnitKind.Mortar)
                world.InstallIndirectWeapon(id, 0, MortarSettings(), 10);
        }
        for (int i = 0; i < 10; i++)
            match.Advance(0.1f);
        var friendlies = new List<int>();
        for (int n = 0; n < 3; n++)
        {
            float jx = (n % 8) * 4f - 14f, jz = ((n / 8) % 8) * 4f - 14f;
            var args = n == 2
                ? Grunt(CrucibleAssaultPlan.SpawnX + jx, CrucibleAssaultPlan.SpawnZ + jz, 0,
                    domain: DirectFireDomain.Vehicle)
                : Grunt(CrucibleAssaultPlan.SpawnX + jx, CrucibleAssaultPlan.SpawnZ + jz, 0);
            int id = world.SpawnReinforcement(args);
            kinds[id] = (CrucibleAssaultPlan.UnitKind)(-1);
            match.IssueOrder(id, UnitOrder.Move, CrucibleAssaultPlan.RallyX, CrucibleAssaultPlan.RallyZ);
            friendlies.Add(id);
        }
        for (int i = 0; i < 300; i++)
            match.Advance(0.1f);
        foreach (int f in friendlies)
            Require(world.Gameplay.HP(f) == Health, "spawned friendlies sit untouched at staging");
        Require(world.IndirectLaunchCount == 0, "no mortar fire on staging");
        int bloodTick = -1, victim = -1;
        string killers = "";
        int enemyShots = 0;
        float maxShotDist = 0f;
        for (int t = 0; t < 12000 && bloodTick < 0; t++)
        {
            match.Advance(0.1f);
            foreach (var shot in world.Gameplay.FiredShots)
            {
                if (world.Gameplay.HP(shot.shooterId) > 0 && kinds.TryGetValue(shot.shooterId, out var k) &&
                    (int)k >= 0)
                {
                    enemyShots++;
                    maxShotDist = Math.Max(maxShotDist, shot.dist);
                }
            }
            foreach (int f in friendlies)
            {
                if (world.Gameplay.HP(f) >= Health)
                    continue;
                bloodTick = t;
                victim = f;
                world.Gameplay.TryGetTrackedUnit(f, out var pose);
                var near = new List<string>();
                foreach (var kv in kinds)
                {
                    if ((int)kv.Value < 0 || world.Gameplay.HP(kv.Key) <= 0 ||
                        !world.Gameplay.TryGetTrackedUnit(kv.Key, out var e))
                        continue;
                    double dx = e.x - pose.x, dz = e.z - pose.z;
                    if (dx * dx + dz * dz <= Envelope(kv.Value) * Envelope(kv.Value))
                        near.Add(kv.Value + "@" + Math.Sqrt(dx * dx + dz * dz).ToString("F0") + "m");
                }
                killers = string.Join(",", near);
            }
        }
        world.Gameplay.TryGetTrackedUnit(victim >= 0 ? victim : friendlies[0], out var end);
        if (bloodTick >= 0)
        {
            Console.WriteLine($"  march: first blood at staging+{(300 + bloodTick) / 10}s, " +
                $"victim z={end.z:F0}, in-envelope shooters: {killers}, " +
                $"enemy shots so far {enemyShots}, longest {maxShotDist:F0} m.");
        }
        else
        {
            Console.WriteLine($"  march: no contact in 12000 ticks, column at z={end.z:F0}, " +
                $"enemy shots {enemyShots}, longest {maxShotDist:F0} m.");
        }
        foreach (int id in friendlies)
        {
            Require(world.Gameplay.HP(id) == Health &&
                world.Gameplay.TryGetTrackedUnit(id, out var pose) &&
                Math.Abs(pose.z - CrucibleAssaultPlan.RallyZ) <= 5f,
                "late ground reinforcements reach the rally at full health");
        }
    }

    // Lethal reach by kind: rifles 200 m, buggy guns 3 km, tank guns 4 km,
    // mortars strike only through launches (counted separately).
    static float Envelope(CrucibleAssaultPlan.UnitKind kind) =>
        kind == CrucibleAssaultPlan.UnitKind.Buggy ? 3100f :
        kind == CrucibleAssaultPlan.UnitKind.IronCurtain ? 4100f :
        kind == (CrucibleAssaultPlan.UnitKind)(-1) ? 200f : 300f;

    // Full-map reach: with the whole roster deployed, hostile mortars never
    // launch at the southern staging area even though 7.24 km ballistics
    // physically reach it; only the 5.5 km ceiling holds them.
    static void StagingAreaSilence()
    {
        var spawns = new List<CrucibleAssaultPlan.Spawn>();
        CrucibleAssaultPlan.Deploy(Seed, 0, spawns.Add);
        var sim = GameplaySim.Flat(10000, 10000, Seed, CrucibleAssaultPlan.Capacity);
        foreach (var s in spawns)
        {
            var args = Grunt(s.X, s.Z, s.Side, s.MaxTargetZ);
            if (s.Kind != CrucibleAssaultPlan.UnitKind.Mortar)
            {
                sim.Spawn(args);
                continue;
            }
            args.slots = new SlotArgs[0];
            args.indirectRange = 7240f;
            args.engageMode = s.EngageModeOverride ?? EngageMode.ExplicitOnly;
            args.autoEngageDistance = s.EngageDistance;
            int gun = sim.Spawn(args);
            sim.world.InstallIndirectWeapon(gun, 0, new IndirectWeaponSettings
            {
                RangeMm = 7240000, RapidMs = 2000L, LaunchSpeedMmPerSecond = 250000,
                ExplosiveYieldGrams = 950, HighArc = true, ExponentQ30 = SimFixed.OneQ30,
                LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
            }, 10);
        }
        int staging = sim.Spawn(Sponge(5000f, 9400f, 0));
        sim.Spawn(Sponge(5000f, 7400f, 0));
        for (int i = 0; i < 200; i++)
            sim.Step();
        Require(sim.world.IndirectLaunchCount == 0, "no mortar launches at the staging area");
        Require(sim.View.HP(staging) == Health, "staging area takes no damage");
        Console.WriteLine("  staging silence: full roster deployed, zero mortar launches in 200 ticks.");
    }

    // Mid-game reinforcements (the assault's at-will spawn buttons): a fresh
    // unit and a fresh mortar mount arm after the first tick and fight under
    // the ceiling, while the construction paths stay pre-tick-only.
    static void ReinforcementSpawns()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 5);
        // Unarmed: it only exists to advance past the first tick, and must
        // not plink the decoy with direct fire mid-fixture.
        var bystander = Grunt(60.5f, 60.5f, 0);
        bystander.slots = new SlotArgs[0];
        int first = sim.Spawn(bystander);
        sim.Step(10);
        Require(sim.View.HP(first) == Health, "pre-tick unit survives to the spawn tick");
        bool threw = false;
        try { sim.world.SpawnGameplayUnit(Grunt(80.5f, 80.5f, 0)); }
        catch (InvalidOperationException) { threw = true; }
        Require(threw, "construction spawn path stays pre-tick-only");
        var gunArgs = Grunt(70.5f, 70.5f, 0, ceiling: 80f);
        gunArgs.slots = new SlotArgs[0];
        gunArgs.indirectRange = 5000f;
        gunArgs.engageMode = EngageMode.AnyTarget;
        gunArgs.autoEngageDistance = AutoEngageDistance.Full;
        int gun = sim.world.SpawnReinforcement(gunArgs);
        Require(sim.View.HP(gun) == Health, "reinforcement spawns after the first tick");
        int north = sim.world.SpawnReinforcement(Sponge(70.5f, 20.5f, 1));
        int south = sim.world.SpawnReinforcement(Sponge(70.5f, 90.5f, 1));
        var settings = new IndirectWeaponSettings
        {
            RangeMm = 5600000, RapidMs = 2000L, LaunchSpeedMmPerSecond = 250000,
            ExplosiveYieldGrams = 950, HighArc = true, ExponentQ30 = SimFixed.OneQ30,
            LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000, FragMhp = 20000
        };
        sim.world.InstallIndirectWeapon(gun, 0, settings, 10);
        threw = false;
        try { sim.world.InstallIndirectWeapon(gun, 0, settings, 10); }
        catch (InvalidOperationException) { threw = true; }
        Require(threw, "live mounts cannot be re-installed after the first tick");
        int before = sim.world.IndirectLaunchCount;
        for (int i = 0; i < 100; i++)
            sim.Step();
        Require(sim.world.IndirectLaunchCount > before, "reinforcement mortar launches");
        Require(sim.View.HP(north) < Health, "reinforcement mortar hits the in-zone target");
        Require(sim.View.HP(south) == Health, "reinforcement mortar respects the ceiling");
        sim.world.ApplyGameplayExplosionDamage(gun, Health * 2, 11f);
        sim.Step();
        Require(!sim.View.TryGetTrackedUnit(gun, out _), "destroyed gun releases its gameplay slot");

        int infantry = sim.world.SpawnReinforcement(bystander);
        Require(infantry == gun, "infantry reuses the destroyed artillery slot");
        Require(sim.world.IndirectAmmoCapacity(infantry, 0) == 0 &&
            !sim.View.TryGetArtilleryBurst(infantry, out _), "infantry inherits no artillery mount or ability");
        var match = new MatchRunner(sim.world);
        match.IssueOrder(infantry, UnitOrder.Move, 60.5f, 40.5f);
        match.Advance(0.1f);
        Require(sim.View.HP(infantry) == Health && sim.View.GetOrder(infantry) == UnitOrder.Move,
            "reused infantry slot starts at full health on its quiet move");

        sim.world.ApplyGameplayExplosionDamage(infantry, Health * 2, 12f);
        sim.Step();
        int replacement = sim.world.SpawnReinforcement(gunArgs);
        Require(replacement == gun, "replacement gun reuses the same gameplay slot");
        sim.world.InstallIndirectWeapon(replacement, 0, settings, 10);
        Require(sim.world.IndirectAmmo(replacement, 0) == 10, "replacement gun starts with full ammo");
        Console.WriteLine($"  reinforcement: post-tick spawn and fresh mount fight, " +
            $"{sim.world.IndirectLaunchCount - before} launches, ceiling holds, recycled slot is clean.");
    }

    static void GroundReinforcementReusesAircraftSlot()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 2);
        var aircraft = Sponge(60.5f, 60.5f, 0);
        aircraft.domain = DirectFireDomain.Aircraft;
        aircraft.airClass = AirMovementClass.QuadPlus;
        aircraft.spawnAltM = 50f;
        int id = sim.Spawn(aircraft);
        sim.Step();
        Require(sim.View.IsAlive(id), "aircraft survives its initial tick");
        sim.world.ApplyGameplayExplosionDamage(id, Health * 2, 0.1f);
        sim.Step();
        Require(!sim.View.TryGetTrackedUnit(id, out _), "destroyed aircraft releases its slot");

        var ground = Sponge(60.5f, 60.5f, 0);
        Require(sim.world.SpawnReinforcement(ground) == id, "ground unit reuses the aircraft slot");
        var match = new MatchRunner(sim.world);
        match.IssueOrder(id, UnitOrder.Move, 60.5f, 40.5f);
        for (int i = 0; i < 10; i++)
        {
            match.Advance(0.1f);
            Require(sim.View.HP(id) == Health, "air contact cannot crash a ground reinforcement");
        }
        Require(sim.View.TryGetTrackedUnit(id, out var pose) && pose.z < ground.z,
            "ground reinforcement moves north from the recycled aircraft slot");
        Console.WriteLine("  aircraft reuse: ground reinforcement keeps full health and moves north.");
    }

    // The authored assault map parses against the Crucible baseline; the
    // 1 m trenches are carved into the paint in code, not strokes.
    static void MapFileParse()
    {
        string path = Path.Combine("Assets", "_Project", "Data", "Maps", "Resources", "OcpMaps", "CrucibleAssault.txt");
        var doc = AuthoredMap.Parse(File.ReadAllText(path));
        Require(doc.Preset == "Crucible", "assault map targets the Crucible baseline");
        Console.WriteLine("  map file: header-only assault asset targets the Crucible baseline.");
    }

    // The real 10 km carve: dug cells drop exactly 3 m below their natural
    // height, gap cells and wall rows stay untouched, each line gets one 2 m
    // occluding surface, and the built world reads the dug floor.
    static void TrenchCarveAndPatches()
    {
        var paint = LargeMapPresets.CreateCrucible();
        var natural = new Dictionary<(int X, int Z), short>();
        // Mid-bowl samples on all three lines, inside one dug segment
        // (x 4000-4059 sits in the [3960, 4060) run): passable, so the single
        // slit row digs and its neighbors stay put.
        foreach (float line in new[] { 1000f, 3000f, 5000f })
        {
            for (int x = 4000; x < 4060; x++)
            {
                natural[(x, (int)line - 1)] = paint.HeightAt(x, (int)line - 1);
                natural[(x, (int)line - 2)] = paint.HeightAt(x, (int)line - 2);
                natural[(x, (int)line)] = paint.HeightAt(x, (int)line);
                natural[(x, (int)line + 1)] = paint.HeightAt(x, (int)line + 1);
            }
        }
        // Gap samples inside a 20 m gap (x 4060-4074) on each line.
        foreach (float line in new[] { 1000f, 3000f, 5000f })
        {
            for (int x = 4060; x < 4075; x++)
                natural[(x, (int)line - 1)] = paint.HeightAt(x, (int)line - 1);
        }
        CrucibleAssaultPlan.CarveTrenches(paint);
        int dug = 0, untouched = 0;
        foreach (var cell in natural)
        {
            short before = cell.Value;
            short after = paint.HeightAt(cell.Key.X, cell.Key.Z);
            bool dugRow = cell.Key.Z == 999 || cell.Key.Z == 2999 || cell.Key.Z == 4999;
            bool gapCell = cell.Key.X >= 4060 && cell.Key.X < 4075;
            if (dugRow && !gapCell && paint.IsPassable(cell.Key.X, cell.Key.Z))
            {
                Require(after == before - 3, $"slit cell drops exactly 3 m at {cell.Key}");
                dug++;
            }
            else
            {
                Require(after == before, $"non-trench cell untouched at {cell.Key}");
                untouched++;
            }
        }
        Require(dug == 180, "all 180 sampled slit cells dug");
        Require(untouched == 585, "gaps and wall rows untouched");
        string path = Path.Combine("Assets", "_Project", "Data", "Maps", "Resources", "OcpMaps", "CrucibleAssault.txt");
        var world = CrucibleAssaultPlan.BuildWorld(AuthoredMap.Parse(File.ReadAllText(path)), Seed, 8, out var built);
        var field = world.BaseTerrain;
        float[] lines = { 1000f, 3000f, 5000f };
        for (int i = 0; i < 3; i++)
        {
            int bottom = ((int)lines[i] - 1) * 100;
            var found = new List<SurfacePatch>();
            world.ReadTerrainFeatures(new BoundsCm(0, bottom, 999975, bottom + 200), found);
            Require(found.Count == 1, $"line {i} surface present");
            var patch = found[0];
            Require(patch.Left == 0 && patch.Bottom == bottom && patch.Right == 999975 &&
                patch.Top == bottom + 100 && patch.SampleSpacingCm == 25, $"line {i} patch rect");
            Require(patch.GeometryCount == 40000 * 5, $"line {i} patch lattice");
            // Center vertex of a dug stretch reads the carved floor.
            int column = 500000 / 25, row = (((int)lines[i] * 100 - 50) - bottom) / 25;
            Require(patch.VertexElevationCm(column, row) ==
                built.HeightAt(5000, ((int)lines[i] - 1)) * 100,
                $"line {i} patch samples the carved paint");
            // Boundary vertices match the live heightfield exactly.
            for (int c = 0; c <= 39999; c += 9999)
            {
                Require(patch.VertexElevationCm(c, 0) == field.ElevationCm(c * 25, bottom),
                    $"line {i} south boundary matches the field");
                Require(patch.VertexElevationCm(c, 4) == field.ElevationCm(c * 25, bottom + 100),
                    $"line {i} north boundary matches the field");
            }
        }
        int surface = world.GetSurface(500000, 99950).ElevationCm;
        Require(surface == built.HeightAt(5000, 999) * 100, "built world reads the dug floor");
        Console.WriteLine("  1 m slit: 180 sampled cells -3 m, gaps and walls untouched, 3 patch surfaces, built world matches paint.");
    }

    static void Require(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException("Crucible assault check failed: " + description);
    }
}
