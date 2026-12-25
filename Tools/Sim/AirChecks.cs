using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

// F-036 general aircraft behavior + F-037 forward-only flight handling,
// headless coverage up to (not including) the Witness implementation.
// Seed 1234 throughout. Provisional constants are asserted here and
// recorded in FEATURES.md.
internal static class AirChecks
{
    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Air: " + detail);
    }

    static SpawnArgs AirBase(AirMovementClass cls, float x, float z, float alt, int side = 0)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 10000, radius = 1f, hitboxWidth = 2f, hitboxLength = 3f, topY = 1f,
            topSpeed = 51f, forwardAcceleration = 10f, braking = 8f,
            reverseSpeed = 0f, rotRadS = 0.5f, turnRadius = 60f,
            airClass = cls, wings = cls == AirMovementClass.ForwardOnly, minFlightHeightM = 15f,
            minSpeedMS = cls == AirMovementClass.ForwardOnly ? 20f : 0f,

            spawnAltM = alt
        };
    }

    static SpawnArgs GroundBase(float x, float z, int side, int hp = 180000, int direct = 14000, int blast = 24000)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
            hp = hp, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f,
            armorDirect = direct, armorBlast = blast
        };
    }

    static readonly SlotArgs Gun = new SlotArgs
    {
        damage = 29000, period = 1f, maxRange = 800f,
        traverseHalfRad = MathF.PI, traverseRadS = 10f, limitElevation = false,
        movingAccuracyReduction = 0f
    };

    internal static void Run()
    {
        DirectBlastProbe();
        BandsAndClimb();
        TurnRate();
        FlightForces();
        ClassCoverage();
        Orbit();
        SteeringSeparation();
        BuildingAvoidance();
        MapEdge();
        AirCheckCadence();
        DetonateChase();
        EngageModes();
        DiveHoldsMaxEnroute();
        DiveRespectsMaxHeight();
        OwaDiveBands();
        OwaDeckStaysLow();
        OwaDeckCrossesRidge();
        OwaCommitImperfect();
        OwaInterceptAbove();
        HitboxCollisions();
        DeleteOrder();
        WarheadOnDeath();
        WarheadOnDirectHit();
        DirectionalWarheads();
        LandingAndTakeoff();
        TakeoffAssistOnce();
        AirPreferenceCommand();
        ShortRunwayFinalAndReplay();
        RotaryVerticalTakeoff();
        ForwardOnlyVerticalLanding();
        LandedWeaponOrders();
        QuietMoveAndHoldFire();
        GravityTax();
        Momentum();
        Placeholders();
        DetonateGround();
        AttackRun();
        MinFlightOverTrenches();
        CheckpointReplay();
        Console.WriteLine("Air checks passed, seed 1234. Bands, classes, orbit, separation, edge, detonation, delete, landing, takeoff, gravity, momentum, checkpoint, dive bands, deck, commit, ceiling.");
    }

    static void DirectBlastProbe()
    {
        var eq = new ExplosionEquations(600, 2400, 268000, 0);
        long area = ExplosionEquations.ProjectedAreaCm2(400, 700, 200, -Sim.Core.SimFixed.OneQ30, 0, 0);
        int dmg = eq.ResolveMhp(24, area, new int[9], 0, false, false, 14000, 24000, 1234);
        Console.WriteLine("  direct blast dmg at 24cm=" + dmg + " lastblast=" + eq.LastBlastCm);
        // Isolated scene replication: one tank, hand-placed 268 HP burst.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        var scene = new Sim.Core.Simulation.ExplosionScene(sim.world, new SimTerrainQueries(sim.world, 2000, 2000));
        scene.Resolve(new PointCm(99776, 100012, 63), eq, 999, 0f, false);
        Console.WriteLine("  isolated scene: rays=" + scene.Rays + " tests=" + scene.Tests +
            " rejected=" + scene.Rejected + " tankhp=" + sim.View.HP(tank));
        // Full roster replication: tank plus the two nearby infantry.
        var sim2 = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank2 = sim2.Spawn(GroundBase(1000, 1000, 1));
        int near2 = sim2.Spawn(GroundBase(1015, 1000, 1, 10000, 0, 0));
        int far2 = sim2.Spawn(GroundBase(1100, 1000, 1, 10000, 0, 0));
        var scene2 = new Sim.Core.Simulation.ExplosionScene(sim2.world, new SimTerrainQueries(sim2.world, 2000, 2000));
        scene2.Resolve(new PointCm(99776, 100012, 63), eq, 999, 0f, false);
        Console.WriteLine("  roster scene: rays=" + scene2.Rays + " tests=" + scene2.Tests +
            " rejected=" + scene2.Rejected + " tankhp=" + sim2.View.HP(tank2) +
            " nearhp=" + sim2.View.HP(near2) + " farhp=" + sim2.View.HP(far2));
        // Same roster, live round seed and time.
        var sim3 = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank3 = sim3.Spawn(GroundBase(1000, 1000, 1));
        int near3 = sim3.Spawn(GroundBase(1015, 1000, 1, 10000, 0, 0));
        int far3 = sim3.Spawn(GroundBase(1100, 1000, 1, 10000, 0, 0));
        var scene3 = new Sim.Core.Simulation.ExplosionScene(sim3.world, new SimTerrainQueries(sim3.world, 2000, 2000));
        scene3.Resolve(new PointCm(99776, 100012, 63), eq, 166, 16.5f, false);
        Console.WriteLine("  liveseed scene: rays=" + scene3.Rays + " tests=" + scene3.Tests +
            " rejected=" + scene3.Rejected + " tankhp=" + sim3.View.HP(tank3) +
            " nearhp=" + sim3.View.HP(near3) + " farhp=" + sim3.View.HP(far3));
    }

    static void BandsAndClimb()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int low = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 500, 500, 100));
        int med = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 600, 500, 4000));
        int high = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 700, 500, 8000));
        sim.Step(1);
        Require(sim.View.AirBand(low) == 0, "100m is Low");
        Require(sim.View.AirBand(med) == 1, "4000m is Medium");
        Require(sim.View.AirBand(high) == 2, "8000m is High");
        Require(Math.Abs(sim.View.AltitudeAGL(low) - 100f) < 1f, "spawn altitude kept");
        sim.Step(600);
        float agl = sim.View.AltitudeAGL(low);
        Require(agl > 500f && agl <= 1505f, "preferred Medium climbs, got " + agl);
        // As-low-as-possible descends to the minimum flight height.
        var sim2 = GameplaySim.Flat(2000, 2000, 1234, 4);
        var args = AirBase(AirMovementClass.QuadPlus, 500, 500, 500);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int desc = sim2.Spawn(args);
        sim2.Step(600);
        float agl2 = sim2.View.AltitudeAGL(desc);
        Require(agl2 >= 14f && agl2 <= 40f, "as-low-as-possible holds min flight, got " + agl2);
    }

    static void TurnRate()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 1000, 1000, 300));
        Require(sim.Order(fwd, UnitOrder.Move, 500, 1000) == CommandResult.Accepted, "turn west");
        TrackedUnit u0;
        Require(sim.View.TryGetTrackedUnit(fwd, out u0), "turn tracked");
        float maxStep = 0f;
        for (int t = 0; t < 10; t++)
        {
            sim.Step();
            var pose = sim.Pose(fwd);
            maxStep = Math.Max(maxStep, Math.Abs(pose.yaw - u0.yaw));
            u0 = pose;
        }
        Require(Math.Abs(maxStep - 0.01f) < 0.00001f, "yaw budget is 0.01 rad/tick, got " + maxStep);
    }

    static void FlightForces()
    {
        float rotation = 120f * MathF.PI / 180f;
        var quad = new FlightLimits(AirMovementClass.QuadPlus, false, 50f, 0f, 0f, 10f, rotation);
        var helo = new FlightLimits(AirMovementClass.BasicHelo, false, 50f, 0f, 0f, 10f, rotation);
        var forward = new FlightLimits(AirMovementClass.ForwardOnly, true, 50f, 20f, 0f, 10f, rotation);
        var vtol = new FlightLimits(AirMovementClass.ForwardVtol, true, 50f, 0f, 20f, 10f, rotation);
        CheckLimits(quad, 8, 12, 12, 600);
        CheckLimits(helo, 12, 4.5, 9, 450);
        CheckLimits(forward, 2.4, 2.4, 12, 300);
        CheckLimits(vtol, 2.4, 2.4, 12, 300);

        var motion = new FlightMotion();
        motion.SetAttitude(0, 0, 0);
        motion.Turn(quad, 90000000, -80000000, 60000000, false);
        Require(Math.Abs(motion.Yaw - quad.Yaw) <= 1 && motion.Pitch == -quad.Pitch && motion.Roll == quad.Roll,
            "rotation applies all three independent axis budgets");
        motion.SetAttitude(0, 0, 0);
        var nose = motion.Attitude.Nose;
        var up = motion.Attitude.Up;
        FlightVector rocket = FlightMotion.AlongCone(new FlightVector(10000, 10000, 0), nose, 1000, false);
        FlightVector rotor = FlightMotion.AlongCone(new FlightVector(10000, 0, 10000), up, 1000, false);
        FlightVector rigid = FlightMotion.AlongCone(new FlightVector(10000, 0, 10000), up, 1000, true);
        Require(rocket.Y >= 965 && rocket.X >= 257 && rocket.X <= 259 && rocket.Z == 0,
            "forward thrust clips onto its 15 degree cone");
        Require(rotor.Z >= 965 && rotor.X >= 257 && rotor.X <= 259 && rotor.Y == 0,
            "helicopter thrust clips onto its 15 degree cone");
        Require(rigid.Z == 1000 && rigid.X == 0 && rigid.Y == 0, "quad thrust acts exactly on body up");

        motion.Apply(quad, default, 0, true);
        Require(motion.Velocity.Length == 0 && quad.Hover == 980, "stationary level quad counters gravity");
        var unpowered = new FlightLimits(AirMovementClass.ForwardOnly, false, 50f, 0f, 0f, 0f, rotation);
        motion.Apply(unpowered, default, 0, false);
        Require(motion.Velocity.Z == -980, "unpowered aircraft receives one gravity step");

        motion.Velocity = new FlightVector(0, 10000, 0);
        Require(Math.Abs(motion.Lift(forward, nose, up, 10000).Z - 490) <= 1,
            "aligned wings at half stall speed receive half lift");
        motion.Velocity = new FlightVector(20000, 0, 0);
        Require(motion.Lift(forward, nose, up, 20000).Length <= 1, "a 90 degree sideslip gives zero lift");
        motion.SetAttitude(0, 0, 30000000);
        motion.Velocity = new FlightVector(0, 25000, 0);
        var banked = motion.Lift(forward, motion.Attitude.Nose, motion.Attitude.Up, 25000);
        Require(Math.Abs(banked.X - 490) <= 2 && Math.Abs(banked.Z - 849) <= 2,
            "banked wings redirect the capped lift toward body up");
        motion.SetAttitude(0, 0, 0);
        motion.Velocity = new FlightVector(0, 49990, 0);
        motion.Apply(forward, new FlightVector(0, 1000, 0), forward.Top, false);
        Require(motion.Velocity.Length == forward.Top, "powered velocity caps at top speed");
        motion.Velocity = new FlightVector(0, 20000, 0);
        motion.Apply(forward, new FlightVector(0, -1000, 0), 0, false);
        Require(motion.Velocity.Length >= forward.Minimum - 1, "braking cannot force below the flight minimum");
        Console.WriteLine("Flight force fixture: 980 mm/s gravity, 600/450/300 mm/s drag, 15-degree cones, banked lift and speed bounds.");

        static void CheckLimits(FlightLimits limits, double yaw, double pitch, double roll, int drag)
        {
            Require(Math.Abs(limits.Yaw - yaw * 1000000) <= 2 && Math.Abs(limits.Pitch - pitch * 1000000) <= 2 &&
                Math.Abs(limits.Roll - roll * 1000000) <= 2, "derived per-tick rotation ratios");
            Require(limits.BrakeAt(limits.Top) == drag && limits.BrakeAt(limits.Top / 2) == drag / 2 &&
                limits.BrakeAt(0) == 0, "drag fraction scales with speed");
        }
    }

    static void ClassCoverage()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int quad = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 200, 200, 100));
        int helo = sim.Spawn(AirBase(AirMovementClass.BasicHelo, 200, 300, 100));
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 200, 400, 100));
        int vtol = sim.Spawn(AirBase(AirMovementClass.ForwardVtol, 200, 500, 100));
        Require(sim.Order(quad, UnitOrder.Move, 1200, 1200) == CommandResult.Accepted, "quad move");
        Require(sim.Order(helo, UnitOrder.Move, 1200, 1300) == CommandResult.Accepted, "helo move");
        Require(sim.Order(fwd, UnitOrder.Move, 1200, 1400) == CommandResult.Accepted, "forward move");
        Require(sim.Order(vtol, UnitOrder.Move, 1200, 1500) == CommandResult.Accepted, "vtol move");
        for (int t = 0; t < 350; t++) sim.Step(1);
        for (int t = 350; t < 800; t++) sim.Step(1);
        foreach (int id in new[] { quad, helo, fwd, vtol })
            Require(sim.View.GetOrder(id) == UnitOrder.HoldFire, "class arrived and holds fire " + id);
    }

    static void Orbit()
    {
        var sim = GameplaySim.Flat(4000, 4000, 1234, 4);
        var args = AirBase(AirMovementClass.ForwardOnly, 2000, 2000, 250);
        args.preferredHeight = PreferredHeight.Low;
        args.topSpeed = 22f;
        int fwd = sim.Spawn(args);
        double swept = 0;
        float prev = 0;
        bool first = true;
        double radiusSum = 0;
        int radiusCount = 0;
        for (int t = 0; t < 1600; t++)
        {
            sim.Step(1);
            TrackedUnit u;
            Require(sim.View.TryGetTrackedUnit(fwd, out u), "orbiter tracked");
            if (first) { prev = u.yaw; first = false; }
            else
            {
                float d = u.yaw - prev;
                while (d > MathF.PI) d -= 2 * MathF.PI;
                while (d <= -MathF.PI) d += 2 * MathF.PI;
                swept += Math.Abs(d);
                prev = u.yaw;
            }
            if (t >= 1200)
            {
                double dx = u.x - 2000, dz = u.z - 2000;
                radiusSum += Math.Sqrt(dx * dx + dz * dz);
                radiusCount++;
            }
        }
        Require(swept > 4 * Math.PI, "forward-only orbits, swept " + swept);
        double meanR = radiusSum / Math.Max(1, radiusCount);
        // Loiter is 1.2x min speed (24 m/s here), so the 0.1 rad/s yaw floor moves 200 -> 240 m.
        Require(meanR >= 228 && meanR <= 324, "orbit radius near derived floor, got " + meanR);
        float agl = sim.View.AltitudeAGL(fwd);
        Require(agl >= 240f && agl <= 260f, "orbit holds preferred height, got " + agl);
    }

    static GameplaySim SwapPair(AirMovementClass cls, out int a, out int b)
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var aa = AirBase(cls, 800, 1000, 250);
        aa.preferredHeight = PreferredHeight.Low;
        aa.topSpeed = 20f;
        aa.yaw = MathF.PI / 2f;
        var bb = AirBase(cls, 1200, 1000, 250);
        bb.preferredHeight = PreferredHeight.Low;
        bb.topSpeed = 20f;
        bb.yaw = -MathF.PI / 2f;
        a = sim.Spawn(aa);
        b = sim.Spawn(bb);
        Require(sim.Order(a, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "swap a");
        Require(sim.Order(b, UnitOrder.Move, 800, 1000) == CommandResult.Accepted, "swap b");
        return sim;
    }

    static void SteeringSeparation()
    {
        int a, b;
        var sim = SwapPair(AirMovementClass.QuadPlus, out a, out b);
        float minGap = float.MaxValue;
        for (int t = 0; t < 600; t++)
        {
            sim.Step(1);
            TrackedUnit ua, ub;
            if (!sim.View.TryGetTrackedUnit(a, out ua) || !sim.View.TryGetTrackedUnit(b, out ub)) break;
            float ya = sim.View.BaseY(a), yb = sim.View.BaseY(b);
            double dx = ua.x - ub.x, dz = ua.z - ub.z, dy = (ya + 0.5) - (yb + 0.5);
            // The two 2 x 3 x 1 m boxes fit inside these spheres. This
            // lower bound on surface clearance is independent of live yaw.
            float gap = (float)Math.Sqrt(dx * dx + dz * dz + dy * dy) - MathF.Sqrt(14f);
            if (gap < minGap) minGap = gap;
        }
        Console.WriteLine("  sep minGap=" + minGap);
        Require(sim.View.IsAlive(a) && sim.View.IsAlive(b), "separated pair survives");
        Require(minGap >= 6f, "rotary keeps two lengths of clearance, min " + minGap);
        int c, d;
        var sim2 = SwapPair(AirMovementClass.ForwardOnly, out c, out d);
        float minGap2 = float.MaxValue;
        for (int t = 0; t < 600; t++)
        {
            sim2.Step(1);
            TrackedUnit uc, ud;
            if (!sim2.View.TryGetTrackedUnit(c, out uc) || !sim2.View.TryGetTrackedUnit(d, out ud)) break;
            float yc = sim2.View.BaseY(c), yd = sim2.View.BaseY(d);
            double dx = uc.x - ud.x, dz = uc.z - ud.z, dy = (yc + 0.5) - (yd + 0.5);
            float gap = (float)Math.Sqrt(dx * dx + dz * dz + dy * dy) - MathF.Sqrt(14f);
            if (gap < minGap2) minGap2 = gap;
        }
        Require(sim2.View.IsAlive(c) && sim2.View.IsAlive(d), "forward pair survives");
        Require(minGap2 >= 15f, "forward-only keeps five lengths of clearance, min " + minGap2);
        Console.WriteLine("Air separation minima: rotary " + minGap + "m, forward " + minGap2 + "m.");
    }

    static void MapEdge()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 1000, 1000, 500));
        Require(sim.Order(fwd, UnitOrder.Move, 1990, 1000) == CommandResult.Accepted, "edge move");
        for (int t = 0; t < 400; t++) sim.Step(1);
        TrackedUnit u;
        Require(sim.View.TryGetTrackedUnit(fwd, out u), "edge unit tracked");
        Require(u.x >= 0 && u.x < 2000 && u.z >= 0 && u.z < 2000, "stays in bounds");
        Require(sim.View.IsAlive(fwd), "edge turn causes no collision");

        var turn = GameplaySim.Flat(2000, 2000, 1234, 4);
        int nearEdge = turn.Spawn(AirBase(AirMovementClass.ForwardOnly, 1900, 1000, 500));
        Require(turn.Order(nearEdge, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "turn inward at edge");
        Require(Math.Abs(turn.Pose(nearEdge).yaw + 0.02f) < 0.001f, "edge adds one yaw step to waypoint steering");
    }

    static void AirCheckCadence()
    {
        var counts = new int[3];
        int changed = 0;
        for (int id = 0; id < 120; id++)
        {
            byte phase = Simulation.GameplayUnits.PickAirCheckPhase(1234, id);
            counts[phase]++;
            if (phase != Simulation.GameplayUnits.PickAirCheckPhase(5678, id)) changed++;
        }
        Require(counts.All(count => count >= 25 && count <= 55) && changed >= 60,
            "the match seed distributes aircraft among all three check phases");

        var edge = GameplaySim.Flat(2000, 2000, 1234, 5);
        var commands = new Command[5];
        var headings = new float[5];
        for (int i = 0; i < commands.Length; i++)
        {
            int z = 500 + 250 * i;
            int id = edge.Spawn(AirBase(AirMovementClass.ForwardOnly, 1900, z, 500));
            commands[i] = new Command(0, (uint)i, CommandKind.GameplayOrder, (uint)id,
                120000, z * 100, 0, (ushort)UnitOrder.Move);
        }
        Simulation edgeReplay = null;
        for (int t = 0; t < 6; t++)
        {
            var results = edge.world.Step(t == 0 ? commands : Array.Empty<Command>());
            for (int i = 0; i < results.Length; i++)
                Require(results[i] == CommandResult.Accepted, "staggered edge Move accepted");
            for (int id = 0; id < commands.Length; id++)
            {
                float yaw = edge.Pose(id).yaw;
                float expected = t % 3 == Simulation.GameplayUnits.PickAirCheckPhase(1234, id) ? 0.02f : 0.01f;
                Require(Math.Abs(headings[id] - yaw - expected) < 0.001f,
                    "only the scheduled edge scan adds a yaw step");
                headings[id] = yaw;
            }
            if (t == 0)
            {
                using var edgeCheckpoint = new MemoryStream();
                edge.world.WriteCheckpoint(edgeCheckpoint);
                edgeCheckpoint.Position = 0;
                edgeReplay = Simulation.ReadCheckpoint(edgeCheckpoint, edge.world.BaseTerrain);
            }
            else
            {
                edgeReplay.Step(Array.Empty<Command>());
                Require(edge.world.ComputeStateHash().AsSpan().SequenceEqual(edgeReplay.ComputeStateHash()),
                    "edge steering and cadence continue identically after restore");
            }
        }

        var lookahead = GameplaySim.Flat(2000, 2000, 1234, 4);
        lookahead.Spawn(GroundBase(1500, 1500, 1));
        var args = AirBase(AirMovementClass.QuadPlus, 1000, 1000, 15);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int aircraft = lookahead.Spawn(args); // Seed 1234 puts ID 1 on the third tick.
        lookahead.world.SetBuildingRayBox(new Occluder(1, new PointCm(100500, 99800, 0),
            new PointCm(100700, 100200, 3000), SurfaceFlags.BlocksMovement));
        lookahead.Step(2);
        Require(Math.Abs(lookahead.View.AirRoll(aircraft)) < 0.001f, "lookahead waits for its phase");
        lookahead.Step();
        Require(Math.Abs(lookahead.View.AirRoll(aircraft)) > 0.01f, "lookahead steers on the third tick");
        using var checkpoint = new MemoryStream();
        lookahead.world.WriteCheckpoint(checkpoint);
        checkpoint.Position = 0;
        var control = Simulation.ReadCheckpoint(checkpoint, lookahead.world.BaseTerrain);
        lookahead.world.RemoveBuildingRayBox(1);
        for (int t = 0; t < 3; t++)
        {
            lookahead.Step();
            control.Step(Array.Empty<Command>());
            float difference = Math.Abs(lookahead.View.AirRoll(aircraft) - control.Gameplay.AirRoll(aircraft));
            Require(t < 2 ? difference < 0.001f : difference > 0.01f,
                "lookahead retains cached steering for two ticks and updates on the third, roll delta " + difference);
        }
        Console.WriteLine($"Air check phases for 120 IDs: {string.Join(", ", counts)}. Edge and lookahead cadence verified.");
    }

    static SpawnArgs Owa(float x, float z, float alt, int side = 0)
    {
        var args = AirBase(AirMovementClass.ForwardOnly, x, z, alt, side);
        args.detonates = true;
        args.warheadBlastMhp = 268000;
        args.warheadFragMhp = 0;
        args.warheadLethalCm = 600;
        args.warheadCasualtyCm = 2400;
        args.minSpeedMS = 20f;
        return args;
    }

    static void DetonateChase()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        int near = sim.Spawn(GroundBase(1015, 1000, 1, 10000, 0, 0));
        int far = sim.Spawn(GroundBase(1100, 1000, 1, 10000, 0, 0));
        int owa = sim.Spawn(Owa(1000, 400, 130));
        Require(sim.Order(owa, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "owa chase");
        bool detonated = false;
        float miss = float.PositiveInfinity;
        for (int t = 0; t < 400; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
            {
                if (e.kind == AirEventKind.Detonated)
                {
                    detonated = true;
                    miss = MathF.Sqrt((e.x - 1000f) * (e.x - 1000f) + (e.z - 1000f) * (e.z - 1000f));
                    Console.WriteLine($"  Chase contact tick {t}, {miss:F2} m from aim");
                }
            }
            if (!sim.View.IsAlive(owa) && detonated) break;
        }
        Console.WriteLine("  end tankhp=" + sim.View.HP(tank) + " nearhp=" + sim.View.HP(near) + " farhp=" + sim.View.HP(far));
        Require(detonated, "detonation event fired");
        Require(!sim.View.IsAlive(owa), "owa consumed");
        Require(miss <= 5f, "Chase reaches the tank's swept contact volume");
        Require(sim.View.HP(tank) <= 110000, "contact blast takes at least 70 HP from the tank");
        Require(sim.View.HP(near) < 10000, "15m splash damages");
        Require(sim.View.HP(far) == 10000 && sim.View.IsAlive(far), "100m unit untouched");
    }

    static void EngageModes()
    {
        // Explicit-only (default): Idle never dives.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(520, 500, 1));
        int owa = sim.Spawn(Owa(500, 500, 300));
        sim.Step(100);
        Require(sim.View.IsAlive(owa), "explicit-only idles");
        Require(sim.View.HP(tank) == 180000, "explicit-only holds fire");
        // Any-target: Idle engages on its own.
        var sim2 = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank2 = sim2.Spawn(GroundBase(1000, 1100, 1));
        var hunter = Owa(1000, 500, 130);
        hunter.engageMode = EngageMode.AnyTarget;
        int owa2 = sim2.Spawn(hunter);
        bool engaged = false;
        for (int t = 0; t < 400; t++)
        {
            sim2.Step(1);
            if (!sim2.View.IsAlive(owa2) || sim2.View.HP(tank2) < 180000) { engaged = true; break; }
        }
        Require(engaged, "any-target engages without orders");
    }

    static void DiveHoldsMaxEnroute()
    {
        // An aligned dive holds max speed on the way in instead of
        // braking to a distance-coupled cap during the approach.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        int owa = sim.Spawn(Owa(1000, 400, 130));
        Require(sim.Order(owa, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "owa chase");
        float peak = 0f;
        for (int t = 0; t < 120; t++)
        {
            sim.Step(1);
            if (sim.View.IsAlive(owa))
                peak = Math.Max(peak, sim.View.AirSpeed(owa));
        }
        Require(peak >= 45f, "aligned dive reaches near max speed enroute, peak=" + peak);
        bool detonated = false;
        for (int t = 0; t < 400 && !detonated; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated) detonated = true;
        }
        Require(detonated, "fast approach still detonates");
    }

    static void DiveRespectsMaxHeight()
    {
        // The dive floor clamps to the ceiling: a munition spawned above
        // its max height is pulled down to it and never climbs back over.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        var args = Owa(400, 1000, 300);
        args.maxHeightM = 150f;
        int owa = sim.Spawn(args);
        Require(sim.Order(owa, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "owa chase");
        float lateMax = 0f;
        for (int t = 0; t < 200; t++)
        {
            sim.Step(1);
            if (t >= 60 && sim.View.IsAlive(owa))
                lateMax = Math.Max(lateMax, sim.View.AltitudeAGL(owa));
            if (!sim.View.IsAlive(owa)) break;
        }
        Require(lateMax <= 160f, "dive stays under the ceiling, max=" + lateMax);
    }


    static void OwaDiveBands()
    {
        Require(Simulation.GameplayUnits.OwaDiveAngle(200f) == 15 &&
            Simulation.GameplayUnits.OwaDiveAngle(200.01f) == 45 &&
            Simulation.GameplayUnits.OwaDiveAngle(500f) == 45 &&
            Simulation.GameplayUnits.OwaDiveAngle(500.01f) == 60, "OWA bands use strict height boundaries");

        CheckDiveBand(650f, 2200f, 60f, UnitOrder.Chase);
        CheckDiveBand(350f, 1500f, 45f, UnitOrder.Chase);
        CheckDiveBand(130f, 850f, 15f, UnitOrder.AttackGround);
    }

    static void CheckDiveBand(float altitude, float run, float desiredAngle, UnitOrder order)
    {
        const float x = 2000f, z = 3500f;
        var sim = GameplaySim.Flat(4500, 5000, 1234, 8);
        int tank = sim.Spawn(GroundBase(x, z, 1));
        int owa = sim.Spawn(Owa(x, z - run, altitude));
        Require(sim.Order(owa, order, x, z, tank) == CommandResult.Accepted, $"OWA {desiredAngle}° order accepted");

        float y = sim.View.BaseY(owa);
        var previous = sim.Pose(owa);
        float peakAngle = 0f, miss = float.PositiveInfinity;
        int atAngle = 0, consecutive = 0;
        Simulation restored = null;
        for (int tick = 0; tick < 900; tick++)
        {
            sim.Step(1);
            if (restored != null)
            {
                restored.Step(Array.Empty<Command>());
                Require(restored.ComputeStateHash().AsSpan().SequenceEqual(sim.world.ComputeStateHash()),
                    "checkpoint resumes the committed OWA approach");
            }
            foreach (var e in sim.world.AirEvents)
                if (e.unitId == owa && e.kind == AirEventKind.Detonated)
                    miss = MathF.Sqrt((x - e.x) * (x - e.x) + (z - e.z) * (z - e.z));
            if (!sim.View.IsAlive(owa)) break;

            var pose = sim.Pose(owa);
            float nextY = sim.View.BaseY(owa);
            float advance = MathF.Sqrt((pose.x - previous.x) * (pose.x - previous.x) +
                (pose.z - previous.z) * (pose.z - previous.z));
            Require(pose.z <= z + 6f, $"OWA {desiredAngle}° dive does not overfly the aim");
            float angle = MathF.Atan2(y - nextY, advance) * 180f / MathF.PI;
            peakAngle = Math.Max(peakAngle, angle);
            consecutive = Math.Abs(angle - desiredAngle) <= 5f ? consecutive + 1 : 0;
            atAngle = Math.Max(consecutive, atAngle);
            if (desiredAngle == 45f && restored == null && nextY < altitude - 50f)
            {
                using var checkpoint = new MemoryStream();
                sim.world.WriteCheckpoint(checkpoint);
                checkpoint.Position = 0;
                restored = Simulation.ReadCheckpoint(checkpoint, sim.world.BaseTerrain);
            }
            previous = pose;
            y = nextY;
        }

        Console.WriteLine($"  OWA {desiredAngle:F0}° profile: peak {peakAngle:F1}°, within 5° for {atAngle} ticks, miss {miss:F2} m");
        if (desiredAngle == 15f)
            Require(peakAngle <= 15.5f, $"shallow OWA profile stays near or below 15°, got {peakAngle:F1}°");
        else
            Require(atAngle >= 5, $"OWA flies within 5° of {desiredAngle}° for at least five ticks");
        Require(miss <= 6f && sim.View.HP(tank) < 180000, $"OWA {desiredAngle}° hits and damages, miss {miss:F2} m");
        if (desiredAngle == 45f) Require(restored != null, "mid-band checkpoint captures committed descent");
    }

    static void OwaDeckStaysLow()
    {
        // Deck OWA from a high start: descends to clearance without popping
        // up, follows the terrain low, then detonates on the target.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        var args = Owa(1000, 400, 30);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int owa = sim.Spawn(args);
        Require(sim.Order(owa, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "deck chase");
        float maxY = sim.View.BaseY(owa);
        float minApproach = float.MaxValue;
        bool detonated = false;
        float miss = float.PositiveInfinity;
        for (int t = 0; t < 900; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated && e.unitId == owa)
                {
                    detonated = true;
                    float dx = e.x - 1000f, dz = e.z - 1000f;
                    miss = MathF.Sqrt(dx * dx + dz * dz);
                }
            if (!sim.View.IsAlive(owa)) break;
            float y = sim.View.BaseY(owa);
            maxY = Math.Max(maxY, y);
            var p = sim.Pose(owa);
            float dist = MathF.Sqrt((p.x - 1000f) * (p.x - 1000f) + (p.z - 1000f) * (p.z - 1000f));
            if (dist > 100f) minApproach = Math.Min(minApproach, y);
        }
        Console.WriteLine($"  OWA deck peak {maxY:F1} m, low approach {minApproach:F1} m, miss {miss:F2} m");
        Require(maxY <= 32f, "deck never pops up above its start, peak " + maxY);
        Require(minApproach >= 5f && minApproach <= 25f, "deck gets down low on approach, min " + minApproach);
        Require(detonated, "deck dive detonates");
        Require(miss <= 15f, $"deck burst lands within 15 m, miss {miss:F2}");
        Require(sim.View.HP(tank) < 180000, "deck burst damages");
    }


    static void OwaCommitImperfect()
    {
        Check(850f, 500f, 220, firstPass: true);
        Check(750f, 800f, 550, firstPass: false);

        static void Check(float x, float z, int deadline, bool firstPass)
        {
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            int tank = sim.Spawn(GroundBase(1000, 1000, 1));
            int owa = sim.Spawn(Owa(x, z, 130));
            Require(sim.Order(owa, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "imperfect chase");
            float miss = float.PositiveInfinity;
            int tick = 0;
            for (; tick < deadline && sim.View.IsAlive(owa); tick++)
            {
                sim.Step(1);
                foreach (var e in sim.world.AirEvents)
                    if (e.unitId == owa && e.kind == AirEventKind.Detonated)
                        miss = MathF.Sqrt((e.x - 1000f) * (e.x - 1000f) + (e.z - 1000f) * (e.z - 1000f));
                if (firstPass && sim.View.IsAlive(owa))
                    Require(sim.Pose(owa).z <= 1006f, "reachable off-axis shot commits on its first pass");
            }
            Console.WriteLine($"  OWA imperfect commit ({x:F0}, {z:F0}): tick {tick}, miss {miss:F2} m");
            Require(miss <= 5f && sim.View.HP(tank) < 180000,
                $"off-axis OWA damages before tick {deadline} and within 5 m, miss {miss:F2} m");
        }
    }

    static void OwaDeckCrossesRidge()
    {
        var attack = Setup(UnitOrder.Chase, out int tank, out int owa);
        var travel = Setup(UnitOrder.Move, out _, out int reference);
        float extraClimb = 0f, crestClearance = float.PositiveInfinity, miss = float.PositiveInfinity;
        for (int tick = 0; tick < 350 && attack.View.IsAlive(owa); tick++)
        {
            attack.Step(1);
            travel.Step(1);
            foreach (var e in attack.world.AirEvents)
                if (e.unitId == owa && e.kind == AirEventKind.Detonated)
                    miss = MathF.Sqrt((e.x - 1000f) * (e.x - 1000f) + (e.z - 1300f) * (e.z - 1300f));
            if (!attack.View.IsAlive(owa)) break;
            float z = attack.Pose(owa).z;
            if (z <= 950f)
                extraClimb = Math.Max(extraClimb, attack.View.BaseY(owa) - travel.View.BaseY(reference));
            if (z >= 930f && z <= 970f)
                crestClearance = Math.Min(crestClearance, attack.View.AltitudeAGL(owa));
        }
        Console.WriteLine($"  OWA ridge: crest clearance {crestClearance:F1} m, extra climb {extraClimb:F2} m, miss {miss:F2} m");
        Require(crestClearance >= 5f && crestClearance < 40f && extraClimb <= 0.5f,
            "Lowest clears the ridge near the deck with no attack-induced climb");
        Require(miss <= 6f && attack.View.HP(tank) < 180000, "Lowest reaches the target beyond the ridge");

        static GameplaySim Setup(UnitOrder order, out int target, out int aircraft)
        {
            var sim = GameplaySim.Flat(2200, 2400, 1234, 8);
            target = sim.Spawn(GroundBase(1000, 1300, 1));
            var args = Owa(1000, 450, 30);
            args.preferredHeight = PreferredHeight.AsLowAsPossible;
            aircraft = sim.Spawn(args);
            const int left = 90000, right = 110000, bottom = 75000, top = 115000;
            const int spacing = Heightfield.SampleCm;
            int width = (right - left) / spacing + 1;
            var heights = new int[width * ((top - bottom) / spacing + 1)];
            for (int z = bottom; z <= top; z += spacing)
                for (int x = left; x <= right; x += spacing)
                    heights[(z - bottom) / spacing * width + (x - left) / spacing] =
                        (int)(2400L * (10000 - Math.Abs(x - 100000)) * (20000 - Math.Abs(z - 95000)) / 200000000);
            var ridge = new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
                left, bottom, right, top, spacing, heights);
            Require(sim.world.TryConstructTerrain(new[] { ridge }), "OWA ridge fixture builds");
            Require(sim.Order(aircraft, order, 1000, 1900, target: target) == CommandResult.Accepted, "OWA ridge order accepted");
            return sim;
        }
    }

    static void OwaInterceptAbove()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var hover = AirBase(AirMovementClass.QuadPlus, 1000, 1200, 150, 1);
        hover.preferredHeight = PreferredHeight.AsLowAsPossible;
        hover.minFlightHeightM = 150f;
        int target = sim.Spawn(hover);
        var args = Owa(1000, 400, 100);
        args.warheadCanTargetAir = true;
        int owa = sim.Spawn(args);
        Require(sim.Order(owa, UnitOrder.Chase, target: target) == CommandResult.Accepted, "air-capable OWA accepts elevated target");
        for (int tick = 0; tick < 250 && sim.View.IsAlive(owa); tick++)
        {
            sim.Step(1);
            if (sim.View.IsAlive(owa))
                Require(sim.Pose(owa).z <= 1206f, "OWA keeps a reachable elevated target on its first pass");
        }
        Require(!sim.View.IsAlive(owa) && sim.View.HP(target) < hover.hp,
            "OWA takes the legal climbing intercept when the target is above the approach");
    }

    static void BuildingAvoidance()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var args = AirBase(AirMovementClass.QuadPlus, 1000, 1000, 20);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int aircraft = sim.Spawn(args);
        sim.world.RegisterGameplayBuilding(new Occluder(1, new PointCm(106000, 99600, 0),
            new PointCm(108000, 100400, 10000), SurfaceFlags.BlocksMovement), 100000, 0, 0);
        Require(sim.Order(aircraft, UnitOrder.Move, 1200, 1000) == CommandResult.Accepted, "move beyond building");
        bool steered = false;
        for (int t = 0; t < 250; t++)
        {
            sim.Step();
            Require(sim.View.IsAlive(aircraft), "aircraft avoids static building");
            var pose = sim.Pose(aircraft);
            if (pose.x < 1060 && Math.Abs(pose.z - 1000f) >= 5f) steered = true;
        }
        Require(steered && sim.Pose(aircraft).x > 1080f, "steers sideways before passing the building");
    }

    static void HitboxCollisions()
    {
        // These 3 m long hitboxes overlap at 2.5 m center distance even
        // though the old 1 m collision circles did not touch.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int far = sim.Spawn(GroundBase(1500, 1500, 1, 10000, 0, 0));
        int a = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 1000, 1000, 200));
        sim.Spawn(GroundBase(1600, 1500, 1, 10000, 0, 0));
        int b = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 1000, 1002.5f, 200));
        Require(Simulation.GameplayUnits.PickAirCheckPhase(1234, a) != 0 &&
            Simulation.GameplayUnits.PickAirCheckPhase(1234, b) != 0,
            "the pair begins on a tick when neither aircraft scans for avoidance");
        sim.Step();
        Require(sim.world.AirEvents.Count == 2 && sim.world.AirEvents.All(e => e.kind == AirEventKind.Crashed),
            "both overlapping aircraft crash on the first tick between avoidance scans");
        Require(!sim.View.IsAlive(a) && !sim.View.IsAlive(b), "both ordinary aircraft are deleted");
        Require(sim.View.HP(far) == 10000, "crash deals no damage");

        foreach (bool munitionFirst in new[] { true, false })
        {
            var mixed = GameplaySim.Flat(2000, 2000, 1234, 8);
            var charge = Owa(1000, 1000, 200);
            var ordinary = AirBase(AirMovementClass.QuadPlus, 1000, 1002.5f, 200);
            int first = mixed.Spawn(munitionFirst ? charge : ordinary);
            int second = mixed.Spawn(munitionFirst ? ordinary : charge);
            int munition = munitionFirst ? first : second;
            mixed.Step();
            Require(mixed.world.AirEvents.Count(e => e.kind == AirEventKind.Detonated && e.unitId == munition) == 1,
                "mixed contact detonates exactly once in either spawn order");
            Require(!mixed.View.IsAlive(first) && !mixed.View.IsAlive(second), "neither aircraft survives mixed contact");
        }

        for (int coastTicks = 60; coastTicks <= 61; coastTicks++)
        {
            var swept = GameplaySim.Flat(2000, 2000, 1234, 8);
            int flying = swept.Spawn(AirBase(AirMovementClass.QuadPlus, 1000, 500, 100));
            Require(swept.Order(flying, UnitOrder.Move, 1000, 1600) == CommandResult.Accepted, "swept collision run");
            swept.Step(coastTicks);
            Require(swept.world.Tick % 3 != Simulation.GameplayUnits.PickAirCheckPhase(1234, flying),
                "the wall encounter lands between avoidance scans");
            var before = swept.Pose(flying);
            const float advanceToWall = 2.5f;
            int wall = (int)Math.Round((before.z + advanceToWall) * 100);
            swept.world.SetBuildingRayBox(new Occluder(1, new PointCm(99600, wall, 0),
                new PointCm(100400, wall + 10, 30000), SurfaceFlags.BlocksMovement));
            using var checkpoint = new MemoryStream();
            swept.world.WriteCheckpoint(checkpoint);
            checkpoint.Position = 0;
            var restored = Simulation.ReadCheckpoint(checkpoint, swept.world.BaseTerrain);
            swept.Step();
            restored.Step(Array.Empty<Command>());
            var impact = swept.world.AirEvents.Single(e => e.unitId == flying);
            Require(impact.kind == AirEventKind.Crashed && !swept.View.IsAlive(flying) &&
                Math.Abs(impact.z - (before.z + advanceToWall - 1.5f)) < 0.15f,
                "the swept nose hits the thin wall on the impact tick");
            Require(swept.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()) &&
                restored.AirEvents.Single(e => e.unitId == flying).z == impact.z,
                "checkpoint restore preserves same-tick contact and impact position");
        }
    }

    static void LandingAndTakeoff()
    {
        var sim = GameplaySim.Flat(4000, 4000, 1234, 8);
        var args = AirBase(AirMovementClass.ForwardOnly, 2000, 1550, 15);
        args.minLandingDistanceM = 100f;
        args.minTakeoffDistanceM = 120f;
        args.takeoffAssist = true;
        int fwd = sim.Spawn(args);
        int tank = sim.Spawn(GroundBase(2075, 2000, 1));
        Require(sim.Order(fwd, UnitOrder.Land, 2000, 2000) == CommandResult.Accepted, "landing order");
        bool landed = false;
        int landTick = -1;
        for (int t = 0; t < 1600; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Landed) landed = true;
            if (sim.View.IsLanded(fwd)) { landTick = t + 1; break; }
        }
        Require(landed && sim.View.IsLanded(fwd), $"forward-only lands on the strip. Alive={sim.View.IsAlive(fwd)}, AGL={sim.View.AltitudeAGL(fwd):F1}");
        Console.WriteLine($"  forward-only 100 m strip rollout stopped in {landTick * 0.1f:F1} s");
        Require(sim.View.GetOrder(fwd) == UnitOrder.Idle, "landing completes the order");
        var stopped = sim.Pose(fwd);
        Require(Math.Abs(stopped.x - 2000f) <= 0.01f && Math.Abs(stopped.z - 2000f) <= 0.01f &&
            Math.Abs(sim.View.AltitudeAGL(fwd)) <= 0.01f, "roll ends at the ordered position on the ground");
        // Landed weapons stay off even with a target in range.
        int fired = 0;
        for (int t = 0; t < 100; t++)
        {
            sim.Step(1);
            fired = Math.Max(fired, sim.View.FiredShots.Count);
        }
        Require(fired == 0, "landed weapons stay off");
        Require(sim.View.HP(tank) == 180000, "landed unit holds fire");
        // Takeoff on a new order: slow taxi roll, assist plume, liftoff.
        Require(sim.Order(fwd, UnitOrder.PriorityMove, 2000, 2600) == CommandResult.Accepted, "priority move starts the runway takeoff");
        bool tookOff = false;
        bool assist = sim.world.AirEvents.Any(e => e.kind == AirEventKind.TakeoffAssist && e.unitId == fwd);
        int liftoffTick = -1;
        for (int t = 0; t < 600; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
            {
                if (e.kind == AirEventKind.TookOff) { tookOff = true; liftoffTick = t; }
                if (e.kind == AirEventKind.TakeoffAssist) assist = true;
            }
            if (tookOff) break;
        }
        Require(assist, "takeoff assist plume fires");
        Require(tookOff && !sim.View.IsLanded(fwd), "forward-only takes off");
        Require(liftoffTick >= 10, "takeoff roll takes time, liftoff at " + liftoffTick);
        Require(sim.View.AltitudeAGL(fwd) >= 15f, "climbs past minimum flight");
    }

    static void DeleteOrder()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int aircraft = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 1000, 500, 100));
        int ground = sim.Spawn(GroundBase(1400, 1000, 0));
        var bystander = AirBase(AirMovementClass.QuadPlus, 1410, 1000, 100, side: 1);
        bystander.hp = 1;
        int enemy = sim.Spawn(bystander);
        var runner = new MatchRunner(sim.world);
        runner.IssueOrder(aircraft, UnitOrder.Move, 1000, 1600);
        runner.Advance(3f);

        var rejected = sim.world.Step(new[]
        {
            new Command(0, 0, CommandKind.GameplayOrder, (uint)aircraft, z: 1, type: (ushort)UnitOrder.Delete),
            new Command(1, 0, CommandKind.GameplayOrder, (uint)aircraft, type: (ushort)UnitOrder.Delete)
        });
        Require(rejected[0] == CommandResult.Invalid && rejected[1] == CommandResult.WrongPlayer &&
            sim.View.IsAlive(aircraft) && sim.world.AirEvents.Count == 0, "queued and enemy delete orders rejected");

        var pose = sim.Pose(aircraft);
        var altitude = sim.View.BaseY(aircraft);
        var speed = sim.View.AirSpeed(aircraft);
        var terrainRevision = sim.world.TerrainRevision;
        runner.IssueOrder(aircraft, UnitOrder.Delete);
        runner.IssueOrder(ground, UnitOrder.Delete);
        Require(sim.View.IsAlive(aircraft) && sim.View.IsAlive(ground),
            "deletion waits for the fixed tick");
        runner.Advance(0.1f);

        var death = sim.world.AirEvents.Single();
        Require(death.kind == AirEventKind.Destroyed && death.unitId == aircraft, "one ordinary aircraft breakup");
        Require(Math.Abs(death.x - pose.x) < 0.01f && Math.Abs(death.z - pose.z) < 0.01f &&
            Math.Abs(death.y - altitude) < 0.01f && death.vz > 10f &&
            Math.Abs(MathF.Sqrt(death.vx * death.vx + death.vy * death.vy + death.vz * death.vz) - speed) < 0.01f,
            "breakup carries the aircraft position and velocity from before deletion");
        Require(!sim.View.IsAlive(aircraft) && !sim.View.IsAlive(ground) &&
            sim.View.HP(enemy) == bystander.hp && sim.world.TerrainRevision == terrainRevision,
            "ordinary deletion consumes the ordered units without damaging bystanders or changing terrain");
        Require(sim.Order(aircraft, UnitOrder.Delete) == CommandResult.UnknownUnit && sim.world.AirEvents.Count == 0,
            "a repeated delete cannot emit a second breakup");

        sim.Damage(enemy, bystander.hp);
        var combatDeath = sim.world.AirEvents.Single();
        Require(combatDeath.kind == AirEventKind.Destroyed && combatDeath.unitId == enemy,
            "lethal combat damage uses the same breakup event");
    }

    static void WarheadOnDeath()
    {
        foreach (bool delete in new[] { true, false })
        {
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            var charge = Owa(1000, 1000, 0);
            charge.startLanded = true;
            int first = sim.Spawn(charge);
            charge.x += 5f;
            charge.hp = 1;
            int second = sim.Spawn(charge);
            const int health = 1000000;
            var nearby = GroundBase(1000, 1002, 0, health, 0, 0);
            nearby.radius = 0.4f;
            nearby.hitboxWidth = nearby.hitboxLength = 0.8f;
            nearby.topY = 1f;
            int friendly = sim.Spawn(nearby);
            nearby.x = 1005f;
            nearby.side = 1;
            int enemy = sim.Spawn(nearby);
            int distant = sim.Spawn(GroundBase(1800, 1005, 1, health, 0, 0));
            sim.Step();
            Require(sim.View.IsLanded(first) && sim.View.IsLanded(second) && sim.world.AirEvents.Count == 0,
                "two armed aircraft are parked before the lethal event");
            if (delete)
                Require(sim.Order(first, UnitOrder.Delete) == CommandResult.Accepted, "armed aircraft delete accepted");
            else
            {
                sim.Damage(first, charge.hp);
                Require(sim.View.IsAlive(first) && sim.world.AirEvents.Count == 0, "nonlethal damage leaves the warhead intact");
                sim.Damage(first, int.MaxValue);
            }

            var bursts = sim.world.AirEvents.ToArray();
            Require(bursts.Length == 2 && bursts.All(e => e.kind == AirEventKind.Detonated) &&
                bursts[0].unitId == first && bursts[1].unitId == second &&
                Math.Abs(bursts[0].x - 1000f) < 0.01f && Math.Abs(bursts[1].x - 1005f) < 0.01f &&
                bursts.All(e => Math.Abs(e.y) < 0.01f), "parked death and chain reaction each detonate once in place");
            Require(!sim.View.IsAlive(first) && !sim.View.IsAlive(second), "both detonated aircraft are consumed");
            Require(sim.View.HP(friendly) < health && sim.View.HP(enemy) < health && sim.View.HP(distant) == health,
                $"warhead damage to friendly, enemy and distant units: {health - sim.View.HP(friendly)}, " +
                $"{health - sim.View.HP(enemy)}, {health - sim.View.HP(distant)} milli-HP");
            Require(sim.Order(first, UnitOrder.Delete) == CommandResult.UnknownUnit && sim.world.AirEvents.Count == 0,
                "a destroyed munition cannot detonate again");
        }
        Console.WriteLine("  armed delete, lethal damage, and chain reaction each detonate once, seed 1234");
    }

    static void WarheadOnDirectHit()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        var aircraft = Owa(1000, 1000, 0);
        aircraft.startLanded = true;
        int target = sim.Spawn(aircraft);
        var shooter = GroundBase(1000, 950, 1);
        var gun = Gun;
        gun.accuracy1m2At500M = 0.99f;
        shooter.slots = new[] { gun };
        int attacker = sim.Spawn(shooter);
        Require(sim.Order(attacker, UnitOrder.Chase, target: target) == CommandResult.Accepted, "armed aircraft can be targeted");
        for (int tick = 0; tick < 20 && sim.View.IsAlive(target); tick++)
            sim.Step();
        Require(!sim.View.IsAlive(target) && sim.firedTotal > 0, "lethal direct hit destroys the parked aircraft");
        var burst = sim.world.AirEvents.Single();
        Require(burst.kind == AirEventKind.Detonated && burst.unitId == target, "lethal direct hit fires one warhead");
    }

    static void DirectionalWarheads()
    {
        foreach (string name in new[] { "Small Shaped Charge", "Explosively Formed Penetrator" })
        {
            var card = File.ReadAllLines($"../docs-rts/Weapons/Propelled/Directional/{name}.md");
            string Field(string key) => card.Single(line => line.StartsWith(key + "::", StringComparison.Ordinal))
                .Split("::")[1].Trim();
            float reachM = float.Parse(Field("forward_damage_reach_m"), CultureInfo.InvariantCulture);
            int maxDamageMhp = int.Parse(Field("max_damage"), CultureInfo.InvariantCulture) * 1000;
            var asset = File.ReadAllLines($"Assets/_Project/Data/Weapons/Explosives/{Field("game_asset")}.asset");
            float AssetNumber(string key) => float.Parse(
                asset.Single(line => line.StartsWith("  " + key + ":", StringComparison.Ordinal)).Split(':')[1],
                CultureInfo.InvariantCulture);
            Require(AssetNumber("forwardDamageReachM") == reachM &&
                AssetNumber("maxDirectionalDamage") * 1000 == maxDamageMhp &&
                AssetNumber("flight") == 3f &&
                AssetNumber("maximumRangeM") == 0f &&
                AssetNumber("casualtyRadiusM") == 0f &&
                AssetNumber("maxBlastDamage") == 0f &&
                AssetNumber("maxFragDamage") == 0f, name + " matches its static payload card");

            const int health = 100000;
            const float noseM = 101.5f;
            var charge = Owa(100, 100, 0);
            charge.startLanded = true;
            charge.warheadForwardReachCm = (int)Math.Round(reachM * 100f);
            charge.warheadMaxDirectMhp = maxDamageMhp;
            // Use the stock OWA's radial settings as well to detect any accidental splash.
            int Fire(float gapM, int directArmor = 0, bool blocked = false, bool intercept = false, bool replay = false)
            {
                var sim = GameplaySim.Flat(300, 300, 1234, 6);
                int carrier = sim.Spawn(charge);
                int target = sim.Spawn(GroundBase(100, noseM + gapM + 3.5f, 1, health, directArmor, 99999));
                int beside = sim.Spawn(GroundBase(104, 102, 1, health, 0, 0));
                int behind = sim.Spawn(GroundBase(100, 96, 1, health, 0, 0));
                int friendly = -1;
                if (intercept)
                {
                    var ally = GroundBase(100, 102, 0, health, 0, 0);
                    ally.radius = 0.2f;
                    ally.hitboxWidth = ally.hitboxLength = 0.4f;
                    friendly = sim.Spawn(ally);
                }
                if (blocked)
                    Require(sim.world.TryConstructTerrain(new[]
                    {
                        new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
                            9990, 10190, 10010, 10210, 10, new[] { 0, 0, 0, 0, 200, 0, 0, 0, 0 })
                    }), name + " cover fixture builds");

                sim.Step();
                using var checkpoint = new MemoryStream();
                if (replay) sim.world.WriteCheckpoint(checkpoint);
                Require(sim.Order(carrier, UnitOrder.Delete) == CommandResult.Accepted, name + " delete accepted");
                Require(sim.world.AirEvents.Count == 1 && sim.world.AirEvents[0].kind == AirEventKind.Detonated,
                    name + " detonates once");
                Require(sim.View.HP(beside) == health && sim.View.HP(behind) == health, name + " has no splash");
                if (intercept)
                    Require(sim.View.HP(friendly) < health, name + " hits the nearest ally");
                int damage = health - sim.View.HP(target);
                if (replay)
                {
                    checkpoint.Position = 0;
                    var restored = Simulation.ReadCheckpoint(checkpoint, sim.world.BaseTerrain);
                    var order = new Command(0, 0, CommandKind.GameplayOrder, (uint)carrier, type: (ushort)UnitOrder.Delete);
                    Require(restored.Step(new[] { order })[0] == CommandResult.Accepted &&
                        restored.Gameplay.HP(target) == health - damage &&
                        restored.AirEvents.Count == 1, name + " keeps reach and damage on checkpoint replay");
                }
                return damage;
            }

            float inside = reachM - 0.05f;
            int hit = Fire(inside, replay: true);
            Require(hit > 0 && hit <= maxDamageMhp, name + " hits a near face within reach and respects its HP cap");
            Require(Fire(reachM + 0.05f) == 0, name + " stops before a face past reach");
            Require(Fire(inside, directArmor: 5000) == hit - 5000, name + " uses direct armor");
            Require(Fire(inside, blocked: true) == 0, name + " stops at terrain blockers");
            Require(Fire(inside, intercept: true) == 0, name + " stops on the first body");

            var collision = GameplaySim.Flat(300, 300, 1234, 3);
            charge.startLanded = false;
            charge.spawnAltM = 0.5f;
            charge.yaw = MathF.PI / 2f;
            int aircraft = collision.Spawn(charge);
            var contactTarget = GroundBase(103.5f, 100, 1, health, 0, 0);
            int contacted = collision.Spawn(contactTarget);
            collision.Step();
            Require(!collision.View.IsAlive(aircraft) && collision.View.HP(contacted) < health &&
                collision.world.AirEvents.Count == 1, name + " hits on airframe contact");
            Console.WriteLine($"  {name}: {reachM} m forward reach, {hit / 1000f:F3} HP on seeded hit, " +
                "range, first body, cover, direct armor, contact and checkpoint passed");
        }
    }

    static void AirPreferenceCommand()
    {
        // The F-036 flight-height button rides a SetAirPreference command:
        // accepted for owned aircraft with a 0-4 band, rejected otherwise,
        // and the cruise altitude follows the new band.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 1000, 1000, 300));
        int tank = sim.Spawn(new SpawnArgs
        {
            x = 500, z = 500, side = 0, domain = DirectFireDomain.Vehicle,
            hp = 10000, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f
        });
        Command pref(PreferredHeight band, int unit, byte player = 0) =>
            new Command(player, 0, CommandKind.SetAirPreference, (uint)unit, x: (int)band);
        var accepted = sim.world.Step(new[] { pref(PreferredHeight.AsLowAsPossible, fwd) });
        Require(accepted[0] == CommandResult.Accepted, "preference accepted");
        for (int t = 0; t < 400; t++) sim.Step(1);
        Require(sim.View.AltitudeAGL(fwd) < 60f, "cruise drops to the floor band");
        var badBand = sim.world.Step(new[] { pref((PreferredHeight)9, fwd) });
        Require(badBand[0] == CommandResult.Invalid, "band 9 rejected");
        var ground = sim.world.Step(new[] { pref(PreferredHeight.Low, tank) });
        Require(ground[0] == CommandResult.Invalid, "ground preference rejected");
        var foe = sim.world.Step(new[] { pref(PreferredHeight.Low, fwd, 1) });
        Require(foe[0] == CommandResult.WrongPlayer, "enemy preference rejected");
    }

    static void TakeoffAssistOnce()
    {
        // Assist fires exactly once per aircraft: the second takeoff after
        // landing again lifts off without a new TakeoffAssist event.
        var sim = GameplaySim.Flat(4000, 4000, 1234, 4);
        var args = AirBase(AirMovementClass.ForwardOnly, 2000, 1550, 15);
        args.minLandingDistanceM = 100f;
        args.minTakeoffDistanceM = 120f;
        args.takeoffAssist = true;
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int fwd = sim.Spawn(args);
        Require(sim.Order(fwd, UnitOrder.Land, 2000, 2000) == CommandResult.Accepted, "assist landing");
        for (int t = 0; t < 1600 && !sim.View.IsLanded(fwd); t++) sim.Step(1);
        Require(sim.View.IsLanded(fwd), "assist aircraft lands");
        int assists = 0;
        // Take off north, settle into the hold, land further north, then
        // take off again on the continuation of the runway: both rolls run with the
        // direction of flight so neither final stalls.
        Require(sim.Order(fwd, UnitOrder.PriorityMove, 2000, 2600) == CommandResult.Accepted, "assist takeoff 0");
        assists += sim.world.AirEvents.Count(e => e.kind == AirEventKind.TakeoffAssist && e.unitId == fwd);
        for (int t = 0; t < 600 && sim.View.IsLanded(fwd); t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.TakeoffAssist) assists++;
        }
        Require(!sim.View.IsLanded(fwd), "assist takeoff lifts 0");
        for (int t = 0; t < 800 && sim.View.IsAlive(fwd) &&
            System.Math.Sqrt(System.Math.Pow(sim.Pose(fwd).x - 2000f, 2) +
                System.Math.Pow(sim.Pose(fwd).z - 2600f, 2)) > 150; t++) sim.Step(1);
        Require(System.Math.Sqrt(System.Math.Pow(sim.Pose(fwd).x - 2000f, 2) +
            System.Math.Pow(sim.Pose(fwd).z - 2600f, 2)) <= 150, "assist takeoff settles");
        Require(sim.Order(fwd, UnitOrder.Land, 2000, 3200) == CommandResult.Accepted, "assist second landing");
        for (int t = 0; t < 1200 && !sim.View.IsLanded(fwd); t++) sim.Step(1);
        Require(sim.View.IsLanded(fwd),
            $"assist aircraft lands again. Alive={sim.View.IsAlive(fwd)} AGL={sim.View.AltitudeAGL(fwd):F1} speed={sim.View.AirSpeed(fwd):F1}");
        Require(sim.Order(fwd, UnitOrder.PriorityMove, 2000, 3700) == CommandResult.Accepted, "assist takeoff 1");
        assists += sim.world.AirEvents.Count(e => e.kind == AirEventKind.TakeoffAssist && e.unitId == fwd);
        for (int t = 0; t < 600 && sim.View.IsLanded(fwd); t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.TakeoffAssist) assists++;
        }
        Require(!sim.View.IsLanded(fwd), "assist takeoff lifts 1");
        Require(assists == 1, "assist fires once per aircraft, got " + assists);
    }

    static void RotaryVerticalTakeoff()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var args = AirBase(AirMovementClass.QuadPlus, 1000, 1000, 300);
        args.minLandingDistanceM = 0f;
        args.minTakeoffDistanceM = 0f;
        int quad = sim.Spawn(args);
        Require(sim.Order(quad, UnitOrder.Land, 1200, 1200) == CommandResult.Accepted, "rotary vertical landing");
        for (int t = 0; t < 900 && !sim.View.IsLanded(quad); t++) sim.Step(1);
        Require(sim.View.IsLanded(quad),
            $"rotary lands. Alive={sim.View.IsAlive(quad)} AGL={sim.View.AltitudeAGL(quad):F1} speed={sim.View.AirSpeed(quad):F2}");
        Require(sim.Order(quad, UnitOrder.Move, 1400, 1400) == CommandResult.Accepted, "rotary takeoff");
        TrackedUnit before;
        Require(sim.View.TryGetTrackedUnit(quad, out before), "rotary tracked");
        bool tookOff = false;
        for (int t = 0; t < 300; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.TookOff) tookOff = true;
            if (tookOff) break;
        }
        Require(tookOff, "rotary lifts vertically without a strip");
    }

    static void ShortRunwayFinalAndReplay()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var args = AirBase(AirMovementClass.ForwardOnly, 1000, 850, 15);
        args.minLandingDistanceM = 100f;
        int aircraft = sim.Spawn(args);
        Require(sim.Order(aircraft, UnitOrder.Land, 1000, 1000) == CommandResult.Accepted, "short runway approach");
        for (int t = 0; t < 1500 && sim.View.AltitudeAGL(aircraft) >= 12f; t++) sim.Step();
        Require(sim.View.IsAlive(aircraft) && !sim.View.IsLanded(aircraft) &&
            sim.View.AltitudeAGL(aircraft) < 12f, "short approach reaches a moving final");
        Require(sim.Order(aircraft, UnitOrder.Move, 1200, 1200) == CommandResult.Invalid, "final is committed");
        Require(sim.Order(aircraft, UnitOrder.HoldFire) == CommandResult.Invalid, "final rejects manual Hold Fire");
        using var stream = new MemoryStream();
        sim.world.WriteCheckpoint(stream);
        stream.Position = 0;
        var restored = Simulation.ReadCheckpoint(stream, sim.world.BaseTerrain);
        for (int t = 0; t < 150 && !sim.View.IsLanded(aircraft); t++)
        {
            sim.Step();
            restored.Step(Array.Empty<Command>());
        }
        Require(sim.View.IsLanded(aircraft) && sim.Pose(aircraft).z == 1000f, "short approach stops on the runway mark");
        Require(restored.ComputeStateHash().AsSpan().SequenceEqual(sim.world.ComputeStateHash()),
            "landing profile and remaining time restore exactly");
    }

    static void ForwardOnlyVerticalLanding()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        var args = AirBase(AirMovementClass.ForwardOnly, 1000, 950, 30);
        args.minLandingDistanceM = 0f;
        args.detonates = true;
        int aircraft = sim.Spawn(args);
        Require(sim.Order(aircraft, UnitOrder.Land, 1000, 1000) == CommandResult.Accepted, "forward-only vertical capability");
        for (int t = 0; t < 450 && !sim.View.IsLanded(aircraft); t++) sim.Step();
        Require(sim.View.IsLanded(aircraft) && sim.Pose(aircraft).z == 1000f,
            $"zero-length landing stops vertically. Alive={sim.View.IsAlive(aircraft)} Z={sim.Pose(aircraft).z:F2} AGL={sim.View.AltitudeAGL(aircraft):F2} speed={sim.View.AirSpeed(aircraft):F2}");
    }

    static void LandedWeaponOrders()
    {
        foreach (var order in new[] { UnitOrder.AttackMove, UnitOrder.PriorityMove, UnitOrder.AttackGround })
        {
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            var args = AirBase(AirMovementClass.QuadPlus, 1000, 1000, 15);
            args.minLandingDistanceM = 0f;
            args.preferredHeight = PreferredHeight.AsLowAsPossible;
            args.slots = new[] { Gun };
            args.engageMode = EngageMode.AnyTarget;
            int aircraft = sim.Spawn(args);
            sim.Spawn(GroundBase(1000, 1200, 1));
            sim.world.InstallIndirectWeapon(aircraft, 1, new IndirectWeaponSettings
            {
                RangeMm = 800000, RapidMs = 1000, HighArc = true,
                ExponentQ30 = SimFixed.OneQ30, AspectQ30 = SimFixed.OneQ30,
                LethalUm = 7000000, CasualtyUm = 34000000, BlastMhp = 3000, FragMhp = 24000
            }, 1);
            Require(sim.Order(aircraft, UnitOrder.Land, 1000, 1000) == CommandResult.Accepted, "armed vertical landing");
            sim.Step(5);
            Require(sim.Order(aircraft, UnitOrder.HoldFire) == CommandResult.Invalid, "committed final holds its order");
            for (int t = 0; t < 300 && !sim.View.IsLanded(aircraft); t++) sim.Step();
            Require(sim.View.IsLanded(aircraft), "armed aircraft came to a stop");
            sim.Step(20);
            Require(sim.firedTotal == 0 && sim.world.IndirectLaunchCount == 0, "parked mounts are silent");
            Require(sim.Order(aircraft, order, 1000, 1200) == CommandResult.Accepted, "armed takeoff order " + order);
            for (int t = 0; t < 300 && sim.View.IsLanded(aircraft); t++)
            {
                Require(sim.firedTotal == 0 && sim.world.IndirectAmmo(aircraft, 1) == 1,
                    "no direct or propelled fire during " + order + " takeoff");
                sim.Step();
            }
            Require(!sim.View.IsLanded(aircraft) && sim.View.AltitudeAGL(aircraft) >= 15f, "takeoff completed " + order);
            for (int t = 0; t < 100 && (sim.firedTotal == 0 || sim.world.IndirectLaunchCount == 0); t++) sim.Step();
            Require(sim.firedTotal > 0 && sim.world.IndirectLaunchCount == 1, "weapons resume after " + order);
        }
    }

    static void QuietMoveAndHoldFire()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        var args = AirBase(AirMovementClass.ForwardOnly, 1000, 600, 100);
        int aircraft = sim.Spawn(args);
        Require(sim.Order(aircraft, UnitOrder.Land, 1000, 1500) == CommandResult.Invalid, "null forbids landing");
        Require(sim.Order(aircraft, UnitOrder.HoldFire) == CommandResult.Accepted, "first manual hold");
        // Idling air records its orbit center, so the first manual hold recalls
        // that point instead of the drifted-into position.
        Require(sim.View.TryGetAirHoldPoint(aircraft, out float hx, out float hz), "idle recorded a point");
        Require(sim.View.GetOrderState(aircraft).destX == hx && sim.View.GetOrderState(aircraft).destZ == hz,
            "first manual hold recalls the idle holding point");
        Require(sim.Order(aircraft, UnitOrder.Move, 1000, 1000) == CommandResult.Accepted, "quiet waypoint");
        Require(sim.Order(aircraft, UnitOrder.Move, 1000, 1400, queue: true) == CommandResult.Accepted,
            "queued quiet waypoint");
        bool advanced = false;
        for (int t = 0; t < 800 && sim.View.GetOrder(aircraft) != UnitOrder.HoldFire; t++)
        {
            sim.Step();
            var state = sim.View.GetOrderState(aircraft);
            if (state.order == UnitOrder.Move && state.destZ == 1400f) advanced = true;
        }
        Require(advanced && sim.View.GetOrder(aircraft) == UnitOrder.HoldFire &&
            sim.View.GetOrderState(aircraft).destZ == 1400f, "first waypoint advances and last waypoint anchors Hold Fire");
        Require(sim.Order(aircraft, UnitOrder.PriorityMove, 1300, 1400) == CommandResult.Accepted, "leave hold point");
        sim.Step(25);
        Require(sim.Order(aircraft, UnitOrder.HoldFire) == CommandResult.Accepted, "return to hold point");
        Require(sim.View.GetOrderState(aircraft).destX == 1000f && sim.View.GetOrderState(aircraft).destZ == 1400f,
            "manual hold returns to previous holding point");
    }

    static void GravityTax()
    {
        var sim = GameplaySim.Flat(3000, 3000, 1234, 8);
        var climb = AirBase(AirMovementClass.ForwardOnly, 500, 500, 15);
        int up = sim.Spawn(climb);
        var descend = AirBase(AirMovementClass.ForwardOnly, 600, 500, 500);
        descend.preferredHeight = PreferredHeight.AsLowAsPossible;
        int down = sim.Spawn(descend);
        int climbTicks = -1, descendTicks = -1;
        for (int t = 0; t < 900; t++)
        {
            sim.Step(1);
            if (climbTicks < 0 && sim.View.AltitudeAGL(up) >= 115f) climbTicks = t;
            if (descendTicks < 0 && sim.View.AltitudeAGL(down) <= 400f) descendTicks = t;
            if (climbTicks >= 0 && descendTicks >= 0) break;
        }
        Require(climbTicks > 0 && descendTicks > 0, "both legs finish");
        Require(descendTicks < climbTicks, "descent benefits from gravity, " + descendTicks + " < " + climbTicks);
        Console.WriteLine("Air gravity tax: climb 100m in " + climbTicks + " ticks, descend 100m in " + descendTicks + " ticks.");
    }

    static void Momentum()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 1000, 1000, 300));
        Require(sim.Order(fwd, UnitOrder.Move, 1000, 1500) == CommandResult.Accepted, "run north");
        sim.Step(30);
        Require(sim.Order(fwd, UnitOrder.Move, 1500, 1030) == CommandResult.Accepted, "turn east");
        TrackedUnit u0;
        Require(sim.View.TryGetTrackedUnit(fwd, out u0), "turn tracked");
        sim.Step(10);
        TrackedUnit u1;
        Require(sim.View.TryGetTrackedUnit(fwd, out u1), "drift tracked");
        float vx = (u1.x - u0.x) / 0.5f, vz = (u1.z - u0.z) / 0.5f;
        float speed = (float)Math.Sqrt(vx * vx + vz * vz);
        Require(speed >= 19.5f, "forward-only holds minimum speed, got " + speed);
        Require(vz > 5f, "momentum persists through the turn, north component " + vz);
        float yaw = u1.yaw;
        float velDir = (float)Math.Atan2(vx, vz);
        float diff = Math.Abs(yaw - velDir);
        while (diff > MathF.PI) diff -= 2 * MathF.PI;
        Require(Math.Abs(diff) > 0.025f, $"heading leads the velocity vector by {Math.Abs(diff):F3} rad");
    }

    static void Placeholders()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        var args = AirBase(AirMovementClass.ForwardOnly, 200, 200, 100);
        args.hardpoints = 2;
        args.gravityBombCapable = true;
        int fwd = sim.Spawn(args);
        Require(sim.Order(fwd, UnitOrder.Move, 1200, 1200) == CommandResult.Accepted, "placeholder move");
        for (int t = 0; t < 800 && sim.View.GetOrder(fwd) != UnitOrder.HoldFire; t++) sim.Step(1);
        Require(sim.View.GetOrder(fwd) == UnitOrder.HoldFire, "placeholder load flies normally");
    }

    static void DetonateGround()
    {
        foreach (var movement in new[] { AirMovementClass.ForwardOnly, AirMovementClass.QuadPlus })
        {
            var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
            int tank = sim.Spawn(GroundBase(1000, 1000, 1));
            var args = Owa(1000, 400, 130);
            args.airClass = movement;
            args.wings = movement == AirMovementClass.ForwardOnly;
            int owa = sim.Spawn(args);
            Require(sim.Order(owa, UnitOrder.AttackGround, 1000, 1000) == CommandResult.Accepted, "OWA ground dive");
            bool detonated = false;
            for (int t = 0; t < 400 && !detonated; t++)
            {
                sim.Step(1);
                detonated = sim.world.AirEvents.Any(e => e.unitId == owa && e.kind == AirEventKind.Detonated);
            }
            Require(detonated && sim.View.HP(tank) < 180000, $"{movement} ground dive detonates and damages");
        }
    }

    static void AttackRun()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundBase(1000, 1000, 1));
        var args = AirBase(AirMovementClass.QuadPlus, 400, 1000, 300);
        args.slots = new[] { Gun };
        int gunship = sim.Spawn(args);
        Require(sim.Order(gunship, UnitOrder.AttackGround, 1000, 1000) == CommandResult.Accepted, "attack run");
        int firedTicks = 0;
        float minAgl = float.MaxValue;
        for (int t = 0; t < 600; t++)
        {
            sim.Step(1);
            if (sim.View.FiredShots.Count > 0) firedTicks++;
            if (sim.View.IsAlive(gunship)) minAgl = Math.Min(minAgl, sim.View.AltitudeAGL(gunship));
        }
        Require(firedTicks > 0, "aircraft fires on the ground point");
        Require(sim.View.IsAlive(gunship), "attack run never crashes");
        Require(minAgl >= 14.5f, "attack run respects minimum flight, min " + minAgl);
        Require(sim.View.HP(tank) < 180000, "attack run hits");
    }

    static void MinFlightOverTrenches()
    {
        var sim = GameplaySim.TrenchRat(1234, 8);
        var args = AirBase(AirMovementClass.QuadPlus, 350, 350, 100);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int quad = sim.Spawn(args);
        Require(sim.Order(quad, UnitOrder.Move, 500, 500) == CommandResult.Accepted, "trench crossing");
        float minAgl = float.MaxValue;
        for (int t = 0; t < 400; t++)
        {
            sim.Step(1);
            if (sim.View.IsAlive(quad)) minAgl = Math.Min(minAgl, sim.View.AltitudeAGL(quad));
        }
        Require(sim.View.IsAlive(quad), "trench crossing survives");
        Require(minAgl >= 14f, "minimum flight holds over terrain, min " + minAgl);
    }

    static void CheckpointReplay()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int fwd = sim.Spawn(AirBase(AirMovementClass.ForwardOnly, 200, 200, 100));
        int quad = sim.Spawn(AirBase(AirMovementClass.QuadPlus, 300, 200, 100));
        sim.Order(fwd, UnitOrder.Move, 1500, 1500);
        sim.Order(quad, UnitOrder.Move, 1500, 1400);
        sim.Step(100);
        byte[] before = sim.world.ComputeStateHash();
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        Require(restored.ComputeStateHash().AsSpan().SequenceEqual(before), "air checkpoint round-trips");
        sim.Step(50);
        for (int t = 0; t < 50; t++) restored.Step(Array.Empty<Command>());
        Require(restored.ComputeStateHash().AsSpan().SequenceEqual(sim.world.ComputeStateHash()),
            "air replay seeks match");
    }
}
