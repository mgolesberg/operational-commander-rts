using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using OCP;
using OCP.Editor;
using Sim.Core;
using Sim.Protocol;

// F-037 Witness coverage, seed 1234 throughout. Uses the Witness card's
// own stats (100/185 km/h, 400 m turn, 6 deg/s yaw, 100 kg warhead)
// through the normal Simulation.Step order path.
internal static class WitnessChecks
{
    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Witness: " + detail);
    }

    static SpawnArgs WitnessArgs(float x, float z, float alt, int side = 0)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 45000, radius = 1.75f, hitboxWidth = 2.5f, hitboxLength = 3.5f, topY = 0.5f,
            topSpeed = 185f / 3.6f, forwardAcceleration = 185f / 3.6f / 10f, braking = 185f / 3.6f / 10f,
            reverseSpeed = 0f, rotRadS = 6f * MathF.PI / 180f, turnRadius = 400f,
            airClass = AirMovementClass.ForwardOnly, minFlightHeightM = 30f,
            minSpeedMS = 100f / 3.6f, minTakeoffDistanceM = 5f,
            verticalAccelMS2 = 8f, gravityAssistMS2 = 4f,
            detonates = true, warheadBlastMhp = 268000, warheadFragMhp = 0,
            warheadLethalCm = 600, warheadCasualtyCm = 2400,
            spawnAltM = alt
        };
    }

    static SpawnArgs GroundTank(float x, float z, int side, int hp = 180000)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
            hp = hp, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f,
            armorDirect = 14000, armorBlast = 24000
        };
    }

    // Door-gun slots mirror the QuadChecks fixture (wide side arcs so a
    // faced target is engageable); the authored 90d arcs live in the def.
    static SlotArgs[] SantiagoGuns()
    {
        var slots = new SlotArgs[2];
        for (int s = 0; s < 2; s++)
        {
            slots[s] = new SlotArgs
            {
                weaponId = 710 + s,
                damage = 24000,
                period = 1f,
                maxRange = 2500f,
                accuracy1m2At500M = 0.3f,
                traverseHalfRad = MathF.PI * 0.75f,
                traverseRadS = 1.5f,
                mountDirRad = s == 0 ? MathF.PI / 2f : -MathF.PI / 2f,
                limitElevation = true,
                minElevationRad = -10f * MathF.PI / 180f,
                maxElevationRad = 75f * MathF.PI / 180f,
                elevationRadS = 90f * MathF.PI / 180f
            };
        }
        return slots;
    }

    static SpawnArgs RetributionArgs(float x, float z, float alt, int side = 0)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 45000, radius = 1.75f, hitboxWidth = 2.5f, hitboxLength = 3.5f, topY = 0.8f,
            topSpeed = 550f / 3.6f, forwardAcceleration = 550f / 3.6f / 10f, braking = 550f / 3.6f / 10f,
            reverseSpeed = 0f, rotRadS = 4f * MathF.PI / 180f, turnRadius = 800f,
            airClass = AirMovementClass.ForwardOnly, minFlightHeightM = 30f,
            minSpeedMS = 170f / 3.6f, minTakeoffDistanceM = 5f,
            verticalAccelMS2 = 8f, gravityAssistMS2 = 4f,
            detonates = true, warheadBlastMhp = 250000, warheadFragMhp = 0,
            warheadLethalCm = 400, warheadCasualtyCm = 1800,
            spawnAltM = alt
        };
    }

    internal static void Run()
    {
        CardAssetParity();
        Orbit();
        Attack();
        LowestAttack();
        ForcedAirCollision();
        ForcedGroundCollision();
        GroundLaunch();
        CrucibleScene();
        Console.WriteLine("Witness checks passed, seed 1234. Orbit, attack, air and ground collision, Crucible scene.");
    }

    static float AssetFloat(string[] lines, string key)
    {
        var line = lines.Single(l => l.StartsWith("  " + key + ":", StringComparison.Ordinal));
        return float.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);
    }

    static void CheckCard(string cardName, string assetName, string warheadGuid)
    {
        var movement = AirMovement.Read($"../docs-rts/Units/Air/{cardName}.md");
        var lines = File.ReadAllLines($"Assets/_Project/Data/Units/{assetName}.asset");
        void Check(string key, float expected, float tolerance)
        {
            float actual = AssetFloat(lines, key);
            if (Math.Abs(actual - expected) > tolerance)
                throw new InvalidOperationException(
                    $"Witness: {assetName} {key}: asset {actual:R}, card {expected:R}");
        }
        Check("topSpeedForwardMS", movement.TopSpeedMS, 0.01f);
        Check("cruiseSpeedMS", movement.TopSpeedMS, 0.01f);
        Check("accelerationForwardMS2", movement.ForwardAcceleration, 0.01f);
        Check("brakingMS2", movement.Braking, 0.01f);
        Check("minimumSpeedForwardMS", movement.MinSpeedMS, 0.01f);
        Check("turnRadiusM", movement.TurnRadiusM, 0.001f);
        Check("rotationDegS", movement.RotationDegS, 0.001f);
        Check("lengthM", movement.LengthM, 0.001f);
        Check("widthM", movement.WidthM, 0.001f);
        Check("heightM", movement.HeightM, 0.001f);
        Check("health", movement.Health, 0.5f);
        Check("maximumHeightM", movement.MaxHeightM, 0.001f);
        Check("minimumFlightHeightM", movement.MinFlightM, 0.001f);
        Check("minimumTakeoffDistanceM", movement.MinTakeoffM, 0.001f);
        Check("minimumLandingDistanceM", movement.MinLandM, 0.001f);
        Check("prototypeVehicleShape", 6f, 0.001f);
        var airClass = lines.Single(l => l.StartsWith("  airMovementClass:", StringComparison.Ordinal));
        Require(airClass.Contains("forward-only"), assetName + " is forward-only");
        var assist = lines.Single(l => l.StartsWith("  takeoffAssist:", StringComparison.Ordinal));
        Require(assist.Contains(movement.TakeoffAssist ? "1" : "0"), assetName + " assist matches card");
        var warhead = lines.Single(l => l.StartsWith("  airWarhead:", StringComparison.Ordinal));
        Require(warhead.Contains(warheadGuid), assetName + " carries its card warhead");
        var detonates = lines.Single(l => l.StartsWith("  detonates:", StringComparison.Ordinal));
        Require(detonates.Contains("1"), assetName + " detonates");
        Console.WriteLine($"  {assetName}: card parity ok.");
    }

    static void CardAssetParity()
    {
        CheckCard("Medium OWA, Witness", "Witness", "57ecc6e8239940d29171e8029e227207");
        CheckCard("Medium OWA, Retribution", "Retribution", "41fdb3ad1bd34fbcbde605e756a36f0a");
    }

    static void Orbit()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        int witness = sim.Spawn(WitnessArgs(1000, 1000, 130));
        double swept = 0;
        float prev = 0;
        bool first = true;
        double radiusSum = 0;
        int radiusCount = 0;
        for (int t = 0; t < 1200; t++)
        {
            sim.Step(1);
            Require(sim.View.IsAlive(witness), "orbiting witness stays alive");
            TrackedUnit u;
            Require(sim.View.TryGetTrackedUnit(witness, out u), "orbiter tracked");
            if (first) { prev = u.yaw; first = false; }
            else
            {
                float d = u.yaw - prev;
                while (d > MathF.PI) d -= 2 * MathF.PI;
                while (d <= -MathF.PI) d += 2 * MathF.PI;
                swept += Math.Abs(d);
                prev = u.yaw;
            }
            if (t >= 1100)
            {
                double dx = u.x - 1000, dz = u.z - 1000;
                radiusSum += Math.Sqrt(dx * dx + dz * dz);
                radiusCount++;
            }
        }
        Require(swept > 2.5 * Math.PI, "witness orbits at idle, swept " + swept);
        double meanR = radiusSum / Math.Max(1, radiusCount);
        // Min orbit = max(turnRadius 400, minSpeed 27.78 / yawRate 0.1047 = 265) = 400.
        Require(meanR >= 330 && meanR <= 480, "witness orbit radius near 400m, got " + meanR);
        Console.WriteLine("  witness orbit meanR=" + meanR + " swept=" + swept);
    }

    static void Attack()
    {
        // Aligned attack run: a 6 deg/s yaw cannot capture from a
        // perpendicular start at 51 m/s (487 m turn radius), so the
        // witness launches south of its target heading north, as fired.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundTank(1000, 1000, 1));
        int witness = sim.Spawn(WitnessArgs(1000, 400, 130));
        Require(sim.Order(witness, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "witness chase");
        bool detonated = false;
        double boomX = 0, boomZ = 0;
        for (int t = 0; t < 400; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated)
                {
                    detonated = true;
                    boomX = e.x;
                    boomZ = e.z;
                    Console.WriteLine($"  boom t={t} at {e.x:F1},{e.z:F1} y={e.y:F1}");
                }
            if (!sim.View.IsAlive(witness) && detonated) break;
        }
        Require(detonated, "witness dive detonates");
        Require(!sim.View.IsAlive(witness), "witness consumed");
        double miss = Math.Sqrt((boomX - 1000) * (boomX - 1000) + (boomZ - 1000) * (boomZ - 1000));
        Require(miss <= 8, "witness hits inside the lethal ring, miss=" + miss);
        Require(sim.View.HP(tank) < 135000, "witness blast guts the tank, hp=" + sim.View.HP(tank));
        Console.WriteLine("  witness attack tankhp=" + sim.View.HP(tank));
    }

    static void ForcedAirCollision()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int witness = sim.Spawn(WitnessArgs(1000, 1000, 130));
        var quad = new SpawnArgs
        {
            x = 1000, z = 1002.5f, yaw = 0f, side = 1,
            domain = DirectFireDomain.Aircraft,
            hp = 10000, radius = 1f, hitboxWidth = 2f, hitboxLength = 3f, topY = 1f,
            topSpeed = 20f, forwardAcceleration = 10f, braking = 8f,
            rotRadS = 0.5f, turnRadius = 60f,
            airClass = AirMovementClass.QuadPlus, minFlightHeightM = 15f,
            verticalAccelMS2 = 8f, gravityAssistMS2 = 4f, spawnAltM = 130f
        };
        int other = sim.Spawn(quad);
        sim.Step();
        int detonations = sim.world.AirEvents.Count(e => e.kind == AirEventKind.Detonated && e.unitId == witness);
        Require(detonations == 1, "forced contact detonates the witness exactly once");
        Require(!sim.View.IsAlive(witness) && !sim.View.IsAlive(other), "neither aircraft survives");
    }

    static void ForcedGroundCollision()
    {
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int tank = sim.Spawn(GroundTank(1000, 1000, 1));
        int witness = sim.Spawn(WitnessArgs(1000, 400, 130));
        Require(sim.Order(witness, UnitOrder.AttackGround, 1000, 1000) == CommandResult.Accepted, "witness ground dive");
        bool detonated = false;
        for (int t = 0; t < 400; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated) detonated = true;
            if (detonated) break;
        }
        Require(detonated, "witness ground dive detonates");
        Require(sim.View.HP(tank) < 180000, "witness ground burst damages");
    }

    static void LowestAttack()
    {
        foreach (var order in new[] { UnitOrder.Chase, UnitOrder.AttackGround })
        {
            var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
            var args = WitnessArgs(1000, 400, 30);
            args.preferredHeight = PreferredHeight.AsLowAsPossible;
            int aircraft = sim.Spawn(args);
            int tank = sim.Spawn(GroundTank(order == UnitOrder.Chase ? 1000 : 1004, 1000, 1));
            Require(sim.Order(aircraft, order, 1000, 1000, target: tank) == CommandResult.Accepted, "Lowest attack accepted");
            float maxAgl = sim.View.AltitudeAGL(aircraft);
            float minApproach = maxAgl;
            for (int tick = 0; tick < 250; tick++)
            {
                sim.Step();
                if (!sim.View.IsAlive(aircraft)) break;
                float agl = sim.View.AltitudeAGL(aircraft);
                maxAgl = Math.Max(maxAgl, agl);
                if (sim.Pose(aircraft).z < 900f)
                    minApproach = Math.Min(minApproach, agl);
            }
            var burst = sim.world.AirEvents.Single(e => e.kind == AirEventKind.Detonated && e.unitId == aircraft);
            float miss = Vector2.Distance(new Vector2(burst.x, burst.z), new Vector2(1000f, 1000f));
            Require(maxAgl <= 30.05f && minApproach >= 29.95f, "Lowest holds 30 m during approach, peak " + maxAgl);
            Require(miss <= 6f && sim.View.HP(tank) < 180000, $"Lowest {order} hits within 6 m, miss {miss:F2}");
            Console.WriteLine($"  Lowest {order}: {maxAgl:F2} m peak AGL, {miss:F2} m from aim");
        }
    }

    static void GroundLaunch()
    {
        // The scene's parked launcher: starts on the ground on HoldFire
        // with a 5 m card takeoff run, sits through 100 ticks, then
        // launches on a hand-issued PriorityMove with an assist plume.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 4);
        var launcher = WitnessArgs(1000, 1000, 0);
        launcher.startLanded = true;
        launcher.minTakeoffDistanceM = 5f;
        launcher.takeoffAssist = true;
        int owa = sim.Spawn(launcher);
        for (int t = 0; t < 100; t++) sim.Step(1);
        Require(sim.View.IsLanded(owa), "launcher stays parked");
        Require(sim.View.IsAlive(owa), "parked launcher alive");
        Require(sim.Order(owa, UnitOrder.HoldFire) == CommandResult.Accepted, "launcher holds");
        for (int t = 0; t < 10; t++) sim.Step(1);
        Require(sim.View.IsLanded(owa), "launcher still parked");
        Require(sim.Order(owa, UnitOrder.PriorityMove, 1000, 1600) == CommandResult.Accepted, "hand launch");
        var ignition = sim.world.AirEvents.Single(e => e.kind == AirEventKind.TakeoffAssist && e.unitId == owa);
        Require(ignition.pitch >= MathF.PI / 4f, "assist launch is at least 45 degrees nose up");
        int liftoffTick = 0;
        for (int tick = 1; tick <= 20; tick++)
        {
            if (tick > 1) sim.Step();
            if (tick == 10)
                Require(sim.View.AltitudeAGL(owa) >= 15f && sim.Pose(owa).z - 1000f <= 15f,
                    "assist climbs at least 15 m in the first second over at most 15 m of ground travel");
            if (liftoffTick == 0 && !sim.View.IsLanded(owa)) liftoffTick = tick;
        }
        Require(liftoffTick > 0 && sim.View.AirSpeed(owa) >= launcher.topSpeed * 0.85f,
            "hand launch reaches flight clearance and near top speed within two seconds");
        Console.WriteLine($"  ground launch: {liftoffTick * 0.1f:F1} s to clearance, {ignition.pitch * 180f / MathF.PI:F0} degrees at ignition, {sim.View.AirSpeed(owa):F1} m/s after boost");
    }

    static void CrucibleScene()
    {
        // Rehearses the Test_Witness choreography on real Crucible terrain
        // (seed 1234): the x=5300 assist strip, the aligned attack lane,
        // and the Retribution orbit. Guards map repaints that break the scene.
        var doc = AuthoredMap.Parse("OCPMAP 2 Crucible");
        Simulation world = LargeMapPresets.BuildAuthored(doc, 1234, 16, out var paint);
        var sim = new GameplaySim(world, new SimTerrainQueries(world, 10000, 10000, paint), paint, null);

        // Every airframe spawns before the first tick: gameplay spawning
        // closes once the world steps.
        var assist = WitnessArgs(5300, 4500, 30);
        assist.minLandingDistanceM = 100f;
        assist.minTakeoffDistanceM = 120f;
        assist.takeoffAssist = true;
        int lander = sim.Spawn(assist);
        int tank = sim.Spawn(GroundTank(5000, 5000, 1));
        var deckAttacker = WitnessArgs(5000, 4400, 30);
        deckAttacker.preferredHeight = PreferredHeight.AsLowAsPossible;
        int attacker = sim.Spawn(deckAttacker);
        int swift = sim.Spawn(RetributionArgs(5800, 4200, 1500));
        var parked = WitnessArgs(5320, 4700, 0);
        parked.startLanded = true;
        parked.minTakeoffDistanceM = 5f;
        parked.takeoffAssist = true;
        int launcher = sim.Spawn(parked);
        var gunshipArgs = QuadChecks.SantiagoArgs(6400, 4400, 250);
        gunshipArgs.slots = SantiagoGuns();
        int gunship = sim.Spawn(gunshipArgs);
        int holdA = sim.Spawn(GroundTank(6400, 5200, 1));
        int holdB = sim.Spawn(GroundTank(6000, 5800, 1));
        Require(sim.Order(lander, UnitOrder.Land, 5300, 4900) == CommandResult.Accepted, "crucible landing");
        Require(sim.Order(attacker, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "crucible chase");
        Require(sim.Order(launcher, UnitOrder.HoldFire) == CommandResult.Accepted, "crucible launcher holds");
        Require(sim.Order(holdA, UnitOrder.HoldFire) == CommandResult.Accepted, "crucible hold A");
        Require(sim.Order(holdB, UnitOrder.HoldFire) == CommandResult.Accepted, "crucible hold B");
        Require(sim.Order(gunship, UnitOrder.Chase, target: holdA) == CommandResult.Accepted, "crucible gun run");

        double swept = 0;
        float prev = 0;
        bool first = true;
        double radiusSum = 0;
        int radiusCount = 0;
        bool landed = false, detonated = false, liftoff = false, assistFired = false, tookOff = false;
        int landTick = -1, liftoffTick = -1;
        double boomX = 0, boomZ = 0;
        float maxAttackerAgl = 0f;
        float minGunshipAgl = float.MaxValue;
        bool gunCeased = false;
        for (int t = 0; t < 1600; t++)
        {
            sim.Step(1);
            if (sim.View.IsAlive(attacker))
                maxAttackerAgl = Math.Max(maxAttackerAgl, sim.View.AltitudeAGL(attacker));
            foreach (var e in sim.world.AirEvents)
            {
                if (e.kind == AirEventKind.TakeoffAssist) assistFired = true;
                if (e.kind == AirEventKind.Detonated && e.unitId == attacker)
                {
                    detonated = true;
                    boomX = e.x;
                    boomZ = e.z;
                    Console.WriteLine($"  crucible boom t={t} at {e.x:F1},{e.z:F1} y={e.y:F1}");
                }
            }
            if (!landed && sim.View.IsLanded(lander))
            {
                landed = true; landTick = t;
                TrackedUnit stopped;
                Require(sim.View.TryGetTrackedUnit(lander, out stopped), "lander tracked");
                Require(Math.Abs(stopped.x - 5300f) <= 1f && Math.Abs(stopped.z - 4900f) <= 1f,
                    "roll ends on the ordered mark");
            }
            if (landed && !tookOff)
            {
                tookOff = true;
                Require(sim.Order(lander, UnitOrder.PriorityMove, 5300, 5900) == CommandResult.Accepted, "crucible takeoff");
            }
            if (tookOff && !liftoff && !sim.View.IsLanded(lander)) { liftoff = true; liftoffTick = t; }
            Require(sim.View.IsAlive(swift), "retribution stays alive orbiting");
            Require(sim.View.IsAlive(gunship), "santiago survives its gun run");
            minGunshipAgl = Math.Min(minGunshipAgl, sim.View.AltitudeAGL(gunship));
            if (!gunCeased && sim.View.HP(holdA) < 180000)
            {
                gunCeased = true;
                Require(sim.Order(gunship, UnitOrder.HoldFire) == CommandResult.Accepted, "gun run ceases");
            }
            TrackedUnit u;
            Require(sim.View.TryGetTrackedUnit(swift, out u), "retribution tracked");
            if (first) { prev = u.yaw; first = false; }
            else
            {
                float d = u.yaw - prev;
                while (d > MathF.PI) d -= 2 * MathF.PI;
                while (d <= -MathF.PI) d += 2 * MathF.PI;
                swept += Math.Abs(d);
                prev = u.yaw;
            }
            if (t >= 1000)
            {
                double dx = u.x - 5800, dz = u.z - 4200;
                radiusSum += Math.Sqrt(dx * dx + dz * dz);
                radiusCount++;
            }
            if (landed && liftoff && detonated && t >= 1400) break;
        }
        Require(landed, "crucible strip lands");
        Require(liftoff && liftoffTick - landTick <= 600, "crucible takeoff lifts");
        Require(assistFired, "crucible assist plume fires");
        // The parked launcher rehearsal: a hand launch north must raise
        // its own assist and lift off the strip.
        Console.WriteLine($"  launcher pre-launch alive={sim.View.IsAlive(launcher)} landed={sim.View.IsLanded(launcher)}");
        Require(sim.View.IsAlive(launcher), "launcher survived the scene");
        Require(sim.Order(launcher, UnitOrder.PriorityMove, 5320, 5300) == CommandResult.Accepted, "crucible hand launch");
        bool parkedAssist = false, parkedLift = false;
        foreach (var e in sim.world.AirEvents)
            if (e.kind == AirEventKind.TakeoffAssist && e.unitId == launcher) parkedAssist = true;
        for (int t = 0; t < 600 && !parkedLift; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.TakeoffAssist && e.unitId == launcher) parkedAssist = true;
            parkedLift = !sim.View.IsLanded(launcher);
        }
        Require(parkedAssist, "parked launcher assist fires");
        Require(parkedLift, "parked launcher lifts off");
        Require(detonated, "crucible attack detonates");
        Require(maxAttackerAgl <= 35f, $"Crucible Lowest approach peaks at {maxAttackerAgl:F2} m AGL");
        double miss = Math.Sqrt((boomX - 5000) * (boomX - 5000) + (boomZ - 5000) * (boomZ - 5000));
        Require(miss <= 8, "crucible attack inside the lethal ring, miss=" + miss);
        Require(!sim.View.IsAlive(attacker), "crucible attacker consumed");
        // Unified blast rolls +-50% and grazing ground rays shield, so the
        // bar is a hit inside the lethal ring plus heavy damage.
        Require(sim.View.HP(tank) < 135000, "crucible attack guts the tank, hp=" + sim.View.HP(tank));
        Require(sim.View.HP(holdA) < 180000, "santiago door guns damage the hold target");
        Require(sim.View.IsAlive(holdB), "untargeted hold spare survives");
        Require(minGunshipAgl > 5f, "gunship never hits the deck, min agl=" + minGunshipAgl);
        Require(swept > 2 * Math.PI, "retribution orbits at idle, swept " + swept);
        double meanR = radiusSum / Math.Max(1, radiusCount);
        // Min orbit is a floor (max(800, minSpeed/yawRate)): the fast, slow-
        // yaw Retribution settles above it.
        Require(meanR >= 750 && meanR <= 1100, "retribution orbit radius near 800m, got " + meanR);
        Console.WriteLine($"  crucible scene: strip lands, assist fires, attack tankhp={sim.View.HP(tank)}, gunship target hp={sim.View.HP(holdA)}, retribution orbit meanR={meanR:F1}");
    }
}
