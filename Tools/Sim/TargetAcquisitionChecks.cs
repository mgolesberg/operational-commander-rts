using System;
using System.Diagnostics;
using System.Linq;
using OCP;
using Sim.Core;

internal static class TargetAcquisitionChecks
{
    const uint Seed = 1234;
    const int Health = 1000000;
    const int IdleInterval = 4 * SimMath.TickRate;

    static SpawnArgs Unit(float x, float z, int side, SlotArgs[] slots = null) => new SpawnArgs
    {
        x = x, z = z, side = side, hp = Health, topY = 2f, radius = .5f, slots = slots,
        domain = DirectFireDomain.Vehicle
    };

    static SlotArgs Gun(float sigma = 0) => new SlotArgs
    {
        damage = 1000, maxRange = 300, period = .1f, sigma = sigma,
        traverseHalfRad = MathF.PI, traverseRadS = 100
    };

    internal static void Run()
    {
        foreach (float x in new[] { 100f, 102f })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 4);
            var slots = new SlotArgs[5];
            slots[4] = Gun();
            sim.Spawn(Unit(100, 100, 0, slots));
            int ally = sim.Spawn(Unit(x, 150, 0));
            int target = sim.Spawn(Unit(100, 200, 1));
            sim.Step();
            bool clear = x == 102;
            Require(sim.View.HP(ally) == Health && (sim.View.HP(target) < Health) == clear &&
                sim.firedTotal == (clear ? 1 : 0), "five-slot clear and blocked launch");
            if (!clear)
            {
                int alternate = sim.world.SpawnReinforcement(Unit(180, 180, 1));
                sim.Step(IdleInterval);
                Require(sim.View.HP(alternate) < Health, "blocked nearest falls back");
                sim.Damage(ally, Health);
                sim.Step(IdleInterval);
                Require(sim.View.HP(target) == Health, "stored alternate retained when nearer line opens");
            }
        }
        PartialExposure();
        UpperCentroidLimit();
        DistinctUpperBlockers();
        BlockerCellBoundaries();
        NearestFirstOrdering();
        AirborneCenterOnly();
        ChaseRepositions();
        ChaseManeuversAroundRidge();
        AirChaseRepositions();
        AircraftElevation();
        RidgeClearance();
        BuildingCover();
        BuildingTargets();
        PropelledBuildingTarget();
        IdleWeaponCadence();
        OrderedWeaponChecks();
        TickTimingLog();
        var spread = GameplaySim.Flat(400, 400, Seed, 3);
        int spreadShooter = spread.Spawn(Unit(100, 100, 0, new[] { Gun(.02f) }));
        int bystander = spread.Spawn(Unit(102, 185, 0));
        spread.Spawn(Unit(100, 200, 1));
        spread.Order(spreadShooter, UnitOrder.AttackMove, 100, 250);
        spread.Step(299);
        Require(spread.firedTotal == 300 && spread.View.HP(bystander) < Health,
            "clear intended ray permits a dispersed shot to hit an ally");
        Console.WriteLine($"F-048 seed {Seed}: clear 1/1, blocked 0/1, retained alternate, 300 dispersed shots, ally HP {spread.View.HP(bystander)}.");
    }

    static void PartialExposure()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 3);
        sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
        var blocker = Unit(100, 190, 0);
        blocker.hitboxWidth = 10;
        blocker.topY = 2.2f;
        int ally = sim.Spawn(blocker);
        var tall = Unit(100, 200, 1);
        tall.topY = 4;
        int target = sim.Spawn(tall);
        sim.Step();
        Require(sim.firedTotal == 1 && sim.View.HP(ally) == Health && sim.View.HP(target) < Health &&
            sim.View.FiredShots[0].dy > .01f, "shot must use the exposed upper sample");
        using var bytes = new System.IO.MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        sim.Step(IdleInterval);
        for (int tick = 0; tick < IdleInterval; tick++) restored.Step(Array.Empty<Sim.Protocol.Command>());
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()),
            "checkpoint restores selected surface sample and mount");
        sim.Damage(ally, Health);
        sim.Step(IdleInterval);
        Require(sim.firedTotal == 3 && MathF.Abs(sim.View.FiredShots[0].dy - .008f) < .0001f,
            "retained target returns to its center at the next check after the obstruction clears");
    }

    static void UpperCentroidLimit()
    {
        foreach (bool building in new[] { false, true })
        foreach (bool upperSideOpen in new[] { true, false })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 3);
            sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
            var wide = Unit(100, 200, 1);
            wide.topY = 4;
            wide.hitboxWidth = 12;
            int target = -1;
            if (building)
                sim.world.RegisterGameplayBuilding(new Occluder(1, new PointCm(9400, 19950, 0),
                    new PointCm(10600, 20050, 400), SurfaceFlags.BlocksRays), Health, 0, 0, side: 1);
            else
                target = sim.Spawn(wide);
            int alternate = sim.Spawn(Unit(150, 220, 1));
            // Leave the bottom exposed in both cases. The narrower blocker
            // also leaves the last upper centroid exposed.
            sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9500, 18900, 170),
                new PointCm(upperSideOpen ? 10100 : 10500, 19100, 500), SurfaceFlags.BlocksRays), Health, 0, 0);
            sim.Step();
            int hp = building ? sim.world.BuildingHealthMhp(1) : sim.View.HP(target);
            Require(sim.firedTotal == 1 && (hp < Health) == upperSideOpen &&
                (sim.View.HP(alternate) < Health) != upperSideOpen,
                $"upper centroid limit at building={building}, upperSideOpen={upperSideOpen}");
        }
    }

    static void AirborneCenterOnly()
    {
        foreach (bool landed in new[] { false, true })
        foreach (bool blocked in new[] { false, true })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 3);
            sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
            var aircraft = Unit(100, 200, 1);
            aircraft.domain = DirectFireDomain.Aircraft;
            aircraft.airClass = AirMovementClass.QuadPlus;
            aircraft.startLanded = landed;
            aircraft.minFlightHeightM = aircraft.spawnAltM = 5;
            aircraft.topY = 4;
            int target = sim.Spawn(aircraft);
            int alternate = sim.Spawn(Unit(150, 220, 1));
            if (blocked)
                sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9500, 18900, 0),
                    new PointCm(10500, 19100, landed ? 260 : 720), SurfaceFlags.BlocksRays), Health, 0, 0);
            sim.Step();
            bool engageAircraft = landed || !blocked;
            Require(sim.firedTotal == 1 && (sim.View.HP(target) < Health) == engageAircraft &&
                (sim.View.HP(alternate) < Health) != engageAircraft,
                $"aircraft target selection at landed={landed}, blocked={blocked}");
        }
    }

    static void BlockerCellBoundaries()
    {
        foreach (bool regional in new[] { false, true })
        foreach (bool blocked in new[] { true, false })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 3);
            sim.Spawn(Unit(99.9f, 100, 0, new[] { Gun() }));
            var cover = Unit(regional ? (blocked ? 150.2f : 150.5f) : (blocked ? 100.65f : 101f), 125, 0);
            // Rotate the long axis across the ray. Even the smaller blocker
            // has its center in the cell adjacent to the shot.
            cover.hitboxLength = regional ? 100 : 1;
            cover.hitboxWidth = 1;
            cover.yaw = MathF.PI / 2;
            int ally = sim.Spawn(cover);
            int target = sim.Spawn(Unit(99.9f, 200, 1));
            sim.Step();
            Require(sim.firedTotal == (blocked ? 0 : 1) && sim.View.HP(ally) == Health &&
                (sim.View.HP(target) < Health) == !blocked,
                $"padded collision coverage across grid boundary at regional={regional}, blocked={blocked}");
        }
    }

    static void DistinctUpperBlockers()
    {
        foreach (bool oneSideOpen in new[] { false, true })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 6);
            sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
            var wide = Unit(100, 200, 1);
            wide.hitboxWidth = 30;
            wide.topY = 4;
            int target = sim.Spawn(wide);
            int alternate = sim.Spawn(Unit(150, 220, 1));
            // Separated bodies occlude separate upper paths. A list gathered
            // only along the first upper ray would miss one of the outer bodies.
            foreach (float x in oneSideOpen ? new[] { 90.9f, 100f } : new[] { 90.9f, 100f, 109.1f })
            {
                var cover = Unit(x, 190, 0);
                cover.topY = 5;
                sim.Spawn(cover);
            }
            sim.Step();
            Require(sim.firedTotal == 1 && (sim.View.HP(target) < Health) == oneSideOpen &&
                (sim.View.HP(alternate) < Health) != oneSideOpen,
                $"shared upper corridor includes distinct blockers at oneSideOpen={oneSideOpen}");
        }
    }

    static void NearestFirstOrdering()
    {
        foreach (bool blockedMinimum in new[] { false, true })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 8);
            var gun = Gun();
            gun.avoidInfantry = true;
            sim.Spawn(Unit(100, 100, 0, new[] { gun }));
            var infantry = Unit(80, 100, 1);
            infantry.domain = DirectFireDomain.Infantry;
            int closerInfantry = sim.Spawn(infantry);
            int nearestVehicle = sim.Spawn(Unit(100, 130, 1));
            int lowerId = sim.Spawn(Unit(130, 140, 1));
            int higherId = sim.Spawn(Unit(70, 140, 1));
            sim.world.RegisterGameplayBuilding(new Occluder(1, new PointCm(14950, 9950, 0),
                new PointCm(15050, 10050, 200), SurfaceFlags.BlocksRays), Health, 0, 0, side: 1);
            if (blockedMinimum) sim.Spawn(Unit(100, 115, 0));
            sim.Step();
            Require(sim.firedTotal == 1 && sim.View.HP(closerInfantry) == Health &&
                (sim.View.HP(nearestVehicle) < Health) == !blockedMinimum &&
                (sim.View.HP(lowerId) < Health) == blockedMinimum &&
                sim.View.HP(higherId) == Health && sim.world.BuildingHealthMhp(1) == Health,
                $"nearest-first preserves infantry preference, distance, kind, and ID at blockedMinimum={blockedMinimum}");
        }
    }

    static void ChaseRepositions()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 4);
        var mobile = Unit(100, 100, 0, new[] { Gun() });
        mobile.topSpeed = 8;
        mobile.forwardAcceleration = mobile.braking = 8;
        mobile.rotRadS = 8;
        int shooter = sim.Spawn(mobile);
        int ally = sim.Spawn(Unit(100, 150, 0));
        int target = sim.Spawn(Unit(100, 200, 1));
        int decoy = sim.Spawn(Unit(125, 125, 1));
        sim.Order(shooter, UnitOrder.Chase, target: target);
        Require(sim.firedTotal == 0, "chase retains blocked target");
        sim.Step(100);
        Require(sim.View.HP(target) < Health && sim.View.HP(ally) == Health && sim.View.HP(decoy) == Health
            && Math.Abs(sim.Pose(shooter).x - 100) > 1, "primary repositions to engage ordered target");
    }

    static void ChaseManeuversAroundRidge()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 4);
        var mobile = Unit(100, 100, 0, new[] { Gun() });
        mobile.topSpeed = 8;
        mobile.forwardAcceleration = mobile.braking = 8;
        mobile.rotRadS = 8;
        int shooter = sim.Spawn(mobile);
        int target = sim.Spawn(Unit(100, 200, 1));
        // A wide solid obstruction across the line of fire, standing in for a
        // ridge: no ±16 m lateral sidestep clears it, so the chaser must
        // maneuver (close/around) instead of holding in place.
        sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(8000, 14800, 0),
            new PointCm(12000, 15200, 1000), SurfaceFlags.BlocksRays), Health, 0, 0);
        sim.Order(shooter, UnitOrder.Chase, target: target);
        Require(sim.firedTotal == 0, "chase holds fire while the ridge blocks the shot");
        float startX = sim.Pose(shooter).x, startZ = sim.Pose(shooter).z;
        sim.Step(400);
        var end = sim.Pose(shooter);
        float moved = MathF.Sqrt((end.x - startX) * (end.x - startX) + (end.z - startZ) * (end.z - startZ));
        Require(moved > 5f, $"chase maneuvers around the ridge instead of staying put (moved {moved:F1} m)");
        Require(sim.View.HP(target) < Health, "chase finds a shot after maneuvering around the ridge");
    }

    static void AirChaseRepositions()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 2);
        var aircraft = Unit(100, 100, 0, new[] { Gun() });
        aircraft.domain = DirectFireDomain.Aircraft;
        aircraft.airClass = AirMovementClass.QuadPlus;
        aircraft.minFlightHeightM = 15;
        aircraft.spawnAltM = 15;
        aircraft.preferredHeight = PreferredHeight.AsLowAsPossible;
        aircraft.topSpeed = 20;
        aircraft.forwardAcceleration = 10;
        aircraft.braking = 8;
        aircraft.rotRadS = 3;
        int shooter = sim.Spawn(aircraft);
        int target = sim.Spawn(Unit(100, 200, 1));
        sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9850, 14900, 0),
            new PointCm(10150, 15100, 10000), SurfaceFlags.BlocksRays), Health, 0, 0);
        sim.Order(shooter, UnitOrder.Chase, target: target);
        Require(sim.firedTotal == 0, "armed aircraft holds the blocked shot");
        sim.Step(150);
        Require(sim.View.HP(target) < Health && sim.world.BuildingHealthMhp(7) == Health,
            "armed aircraft finds a lateral line to its ordered target");
    }

    static void AircraftElevation()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 3);
        var gun = Gun();
        gun.limitElevation = true;
        gun.minElevationRad = -.1f;
        gun.maxElevationRad = .1f;
        gun.elevationRadS = 10;
        sim.Spawn(Unit(100, 100, 0, new[] { gun }));
        var high = Unit(100, 140, 1);
        high.domain = DirectFireDomain.Aircraft;
        high.airClass = AirMovementClass.QuadPlus;
        high.minFlightHeightM = 35;
        high.spawnAltM = 50;
        int aircraft = sim.Spawn(high);
        int ground = sim.Spawn(Unit(150, 180, 1));
        sim.Step(8);
        Require(sim.View.HP(aircraft) == Health && sim.View.HP(ground) < Health && sim.firedTotal == 1,
            "gun skips a closer aircraft outside its elevation arc");
    }

    static void BuildingCover()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 2);
        sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
        int target = sim.Spawn(Unit(100, 200, 1));
        sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9000, 14800, 0),
            new PointCm(11000, 15200, 1000), SurfaceFlags.BlocksRays), Health, 0, 0);
        sim.Step(8);
        Require(sim.firedTotal == 0 && sim.View.HP(target) == Health,
            "registered solid building covers every sample");
    }

    static void RidgeClearance()
    {
        const int stride = Heightfield.SamplesPerTile + 1;
        var samples = new short[stride * stride];
        for (int row = 40; row <= 42; row++)
            Array.Fill(samples, (short)100, row * stride, stride);
        var field = new Heightfield(1, 1, samples);
        var world = new Simulation(2, field.WidthCm, field.HeightCm, Seed,
            new[] { new Sim.Content.UnitType(100, 100, 200, 100) }, field);
        var sim = new GameplaySim(world, new SimTerrainQueries(world, 400, 400), null, null);
        sim.Spawn(Unit(100, 80, 0, new[] { Gun() }));
        int target = sim.Spawn(Unit(100, 330, 1));
        sim.Step();
        Require(sim.firedTotal == 0 && sim.View.HP(target) == Health, "solid base ridge blocks the silhouette");

        const int cutStride = 5;
        var cutHeights = new int[cutStride * cutStride];
        for (int row = 1; row <= 3; row++)
        {
            cutHeights[row * cutStride] = 1000;
            cutHeights[row * cutStride + cutStride - 1] = 1000;
        }
        var cut = new SurfacePatch(1, FeatureKind.Trench, 0, 0, SurfaceFlags.BlocksRays,
            9000, 19500, 11000, 21500, 500, cutHeights);
        Require(sim.Construct(cut), "ridge cut matches the base terrain at the patch boundary");
        sim.Step(IdleInterval - 1);
        Require(sim.firedTotal == 1 && sim.View.HP(target) < Health &&
            MathF.Abs(sim.View.FiredShots[0].dy + .0008f) < .0001f,
            "terrain patch covering the ridge section lets the center ray through");
    }

    static void BuildingTargets()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 3);
        sim.Spawn(Unit(100, 100, 0, new[] { Gun() }));
        int unit = sim.Spawn(Unit(100, 220, 1));
        sim.world.RegisterGameplayBuilding(new Occluder(1, new PointCm(9900, 14500, 0),
            new PointCm(10100, 15500, 300), SurfaceFlags.BlocksRays), 2500, 0, 0, side: 1);
        sim.world.RegisterGameplayBuilding(new Occluder(2, new PointCm(11200, 12800, 0),
            new PointCm(11400, 13200, 300), SurfaceFlags.BlocksRays), Health, 0, 0, side: 0);
        sim.Step();
        Require(sim.firedTotal == 1 && sim.View.HP(unit) == Health &&
            sim.world.BuildingHealthMhp(1) is > 0 and < 2500 &&
            sim.world.BuildingHealthMhp(2) == Health && sim.View.FiredShots[0].dist < 50,
            "select the enemy building and resolve its physical ray hit");

        using var bytes = new System.IO.MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        sim.Step(3 * IdleInterval);
        for (int i = 0; i < 3 * IdleInterval; i++) restored.Step(Array.Empty<Sim.Protocol.Command>());
        Require(sim.world.BuildingHealthMhp(1) == 0 && sim.View.HP(unit) < Health &&
            sim.world.BuildingHealthMhp(2) == Health &&
            sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()),
            "checkpoint keeps building faction and mount target through destruction and reacquisition");
    }

    static void PropelledBuildingTarget()
    {
        var sim = GameplaySim.Flat(400, 400, Seed, 2);
        var artillery = Unit(100, 100, 0);
        artillery.engageMode = EngageMode.AnyTarget;
        int shooter = sim.Spawn(artillery);
        sim.Spawn(Unit(100, 250, 1));
        sim.world.RegisterGameplayBuilding(new Occluder(7, new PointCm(9800, 14800, 0),
            new PointCm(10200, 15200, 300), SurfaceFlags.BlocksRays), Health, 0, 0, side: 1);
        sim.world.InstallIndirectWeapon(shooter, 0, new IndirectWeaponSettings
        {
            RangeMm = 300000, RapidMs = 1000, LaunchSpeedMmPerSecond = 100000,
            HighArc = true, ExplosiveYieldGrams = 1000, ExponentQ30 = SimFixed.OneQ30,
            LethalUm = 5000000, CasualtyUm = 10000000, BlastMhp = 100000
        }, 1);
        sim.Step(100);
        Require(sim.world.IndirectLaunchCount == 1 && sim.world.BuildingHealthMhp(7) < Health,
            "propelled mount acquires and damages a closer enemy building");
    }

    static void IdleWeaponCadence()
    {
        var sim = GameplaySim.Flat(1000, 400, Seed, IdleInterval * 2);
        var slow = Gun();
        slow.period = 10;
        for (int i = 0; i < IdleInterval; i++)
        {
            float x = 100 + 20 * i;
            var unit = Unit(x, 100, 0, new[] { Gun(), slow });
            unit.engageMode = EngageMode.AnyTarget;
            int shooter = sim.Spawn(unit);
            sim.world.InstallIndirectWeapon(shooter, 2, CadenceShell(), 3);
        }
        for (int i = 0; i < IdleInterval; i++)
            sim.Spawn(Unit(100 + 20 * i, 150, 1));
        sim.world.MeasureGameplayTicks = true;

        var firstCheck = new int[IdleInterval];
        for (int tick = 1; tick <= 2 * IdleInterval; tick++)
        {
            sim.Step();
            var timings = sim.world.LastGameplayTickTimings;
            var shots = sim.View.FiredShots;
            bool firstInterval = tick <= IdleInterval;
            Require(timings.DirectTargetChecks == 2 && timings.PropelledTargetChecks == 1,
                $"one of 40 idle units checks both direct mounts and its propelled mount on tick {tick}");
            Require(shots.Count == (firstInterval ? 2 : 1) && shots[0].weaponSlot == 0 &&
                sim.world.IndirectLaunches.Count == (firstInterval ? 1 : 0),
                $"only ready weapons may launch on the scheduled tick {tick}");
            int shooter = shots[0].shooterId;
            if (firstInterval)
            {
                Require(firstCheck[shooter] == 0 && shots[1].shooterId == shooter, "both direct mounts share the unit phase");
                firstCheck[shooter] = tick;
            }
            else
                Require(tick - firstCheck[shooter] == IdleInterval, "idle phase repeats every four seconds");
        }
    }

    static void OrderedWeaponChecks()
    {
        foreach (bool airborne in new[] { false, true })
        foreach (var order in new[] { UnitOrder.Idle, UnitOrder.HoldFire, UnitOrder.Move })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 2);
            var unit = Unit(100, 100, 0, new[] { Gun() });
            unit.engageMode = EngageMode.AnyTarget;
            unit.topSpeed = unit.forwardAcceleration = unit.braking = 5;
            unit.rotRadS = 4;
            if (airborne)
            {
                unit.domain = DirectFireDomain.Aircraft;
                unit.airClass = AirMovementClass.QuadPlus;
                unit.minFlightHeightM = unit.spawnAltM = 10;
            }
            int shooter = sim.Spawn(unit);
            int target = sim.Spawn(Unit(100, 150, 1));
            sim.world.InstallIndirectWeapon(shooter, 1, CadenceShell(), 3);
            sim.world.MeasureGameplayTicks = true;

            Require(sim.Order(shooter, order, 300, 100) == Sim.Protocol.CommandResult.Accepted, "order accepted");
            for (int tick = 1; tick <= 2 * IdleInterval; tick++)
            {
                if (tick > 1) sim.Step();
                var timings = sim.world.LastGameplayTickTimings;
                int checks = order == UnitOrder.Idle && (tick - 1) % IdleInterval == 0 ? 1 : 0;
                Require(sim.View.GetOrder(shooter) == order && timings.DirectTargetChecks == checks &&
                    timings.PropelledTargetChecks == checks,
                    $"expected {checks} targeting checks under {order} at tick {tick}, airborne={airborne}");
                if (order != UnitOrder.Idle)
                    Require(sim.firedTotal == 0 && sim.world.IndirectLaunchCount == 0 && sim.View.HP(target) == Health,
                        $"zero launches or damage under {order} at tick {tick}, airborne={airborne}");
            }
        }

        var active = GameplaySim.Flat(400, 400, Seed, 2);
        var gun = Gun();
        gun.period = 10;
        int attacker = active.Spawn(Unit(100, 100, 0, new[] { gun }));
        active.Spawn(Unit(100, 150, 1));
        active.world.MeasureGameplayTicks = true;
        active.Step();
        Require(active.Order(attacker, UnitOrder.AttackMove, 100, 250) == Sim.Protocol.CommandResult.Accepted,
            "Attack Move accepted off the idle phase while the primary is cooling");
        for (int tick = 0; tick < 8; tick++)
        {
            if (tick > 0) active.Step();
            // Ticks 2..9 for attacker id 0 slot 0: the Idle tick already fired,
            // so the Attack Move primary is cooling throughout. It only
            // re-evaluates every fourth tick like a secondary. Holding stays
            // true on off ticks via the retained mount target so the unit keeps
            // steering toward the last selection instead of resuming travel.
            long worldTick = (long)active.world.Tick;
            // EvaluationDue runs during phases with the prior tick, so the
            // fourth-tick phase lands on new ticks 1 mod 4 for id 0 slot 0.
            int expectedChecks = ((worldTick - 1) & 3) == 0 ? 1 : 0;
            int actualChecks = active.world.LastGameplayTickTimings.DirectTargetChecks;
            bool holding = active.View.GetOrderState(attacker).holding;
            Require(actualChecks == expectedChecks && active.firedTotal == 1 && holding,
                $"Attack Move cooling primary tick {worldTick} expectedChecks={expectedChecks} actualChecks={actualChecks} firedTotal={active.firedTotal} holding={holding}");
        }
        Console.WriteLine("Idle cadence: 80 ticks across 40 phases. Attack Move cooling primary checks every fourth tick with retained holding. Ground and air quiet orders make zero checks.");
    }

    static IndirectWeaponSettings CadenceShell() => new IndirectWeaponSettings
    {
        RangeMm = 100000, RapidMs = 10000, LethalUm = 1000000, CasualtyUm = 2000000, BlastMhp = 1000
    };

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    static void TickTimingLog()
    {
        GameplaySim Create()
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 2);
            var armed = Unit(100, 100, 0, new[] { Gun() });
            armed.engageMode = EngageMode.AnyTarget;
            int shooter = sim.Spawn(armed);
            sim.Spawn(Unit(100, 180, 1));
            sim.world.InstallIndirectWeapon(shooter, 1, new IndirectWeaponSettings
            {
                RangeMm = 300000, RapidMs = 1000, LaunchSpeedMmPerSecond = 100000,
                HighArc = true, ExplosiveYieldGrams = 1000, ExponentQ30 = SimFixed.OneQ30,
                LethalUm = 5000000, CasualtyUm = 10000000, BlastMhp = 100000
            }, 1);
            return sim;
        }

        var timed = Create();
        var reference = Create();
        var match = new MatchRunner(timed.world);
        Require(match.AverageTickMilliseconds == 0 && match.RollingAverageTickMilliseconds == 0,
            "both tick averages start at zero");
        string callbacks = "";
        match.BeforeTick += () => callbacks += "before ";
        match.PresentTick += _ => callbacks += "present ";
        match.AfterTick += _ => callbacks += "after ";
        var samples = new System.Collections.Generic.List<MatchRunner.TickTimingSample>();
        match.RecordTickTiming = sample =>
        {
            Require(callbacks == "before present after ", "record timing after all callbacks");
            callbacks = "";
            samples.Add(sample);
        };
        match.Advance(.21f);
        reference.Step(2);
        Require(samples.Count == 2 && samples[0].Tick == 1 && samples[1].Tick == 2,
            "produce a separate timing row for each tick in a frame");
        double ExpectedAverage(int count) =>
            samples.Skip(samples.Count - count).Average(sample => sample.Total) * 1000.0 / Stopwatch.Frequency;
        Require(Math.Abs(match.AverageTickMilliseconds - ExpectedAverage(2)) < 1e-9 &&
            Math.Abs(match.RollingAverageTickMilliseconds - ExpectedAverage(2)) < 1e-9,
            "both tick averages use the available samples before the window fills");
        var first = samples[0];
        var gameplay = first.Gameplay;
        long simulationPhases = gameplay.Commands + gameplay.Setup + gameplay.UnitActions + gameplay.Riders +
            gameplay.AirContacts + gameplay.DirectCombat + gameplay.AirWarheads + gameplay.DamageCleanup +
            gameplay.IndirectTracking + gameplay.IndirectImpacts + gameplay.IndirectFire;
        Require(first.Total == first.Before + first.Simulation + first.Presentation + first.After &&
            first.Simulation >= simulationPhases && gameplay.DirectTargeting > 0 &&
            gameplay.DirectTargeting <= gameplay.UnitActions && gameplay.PropelledTargeting > 0 &&
            gameplay.PropelledTargeting <= gameplay.IndirectFire && samples[1].Gameplay.PropelledTargeting == 0,
            "phase boundaries account for the tick, targeting is nested and counters reset each tick");
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var row = first.ToCsv(7).Split(',');
            Require(row.Length == MatchRunner.TickTimingSample.CsvHeader.Split(',').Length &&
                row[0] == "7" && row[1] == "1" && row[3].Contains('.'), "CSV uses invariant milliseconds and aligned columns");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }

        for (int i = 0; i < 11; i++)
            match.Advance(.1f);
        reference.Step(11);
        Require(samples.Count == 13 && Math.Abs(match.RollingAverageTickMilliseconds - ExpectedAverage(10)) < 1e-9 &&
            Math.Abs(match.AverageTickMilliseconds - ExpectedAverage(13)) < 1e-9,
            "rolling average uses the latest ten ticks and overall average uses all thirteen");

        match.RecordTickTiming = null;
        match.Advance(.1f);
        reference.Step();
        Require(samples.Count == 13 && timed.world.LastGameplayTickTimings.UnitActions == 0 &&
            timed.world.ComputeStateHash().AsSpan().SequenceEqual(reference.world.ComputeStateHash()),
            "disabling diagnostics stops measurement and timing leaves simulation state identical");
    }
}
