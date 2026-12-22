using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OCP;
using OCP.Editor;
using Sim.Core;
using Sim.Protocol;

// F-040 Basic Drones headless fixture. Every test spells out its starting
// state, input, observable result, and threshold; the suite runs through
// the normal entry point (Simulation.Step with Sim.Protocol commands).
// Seed 1234 throughout. The Shark is a micro quad-plus OWA: 0.35 m span,
// 1 m flight floor, 150 km/h top speed, 540 deg/s rotation, detonates with
// the Small Shaped Charge directional warhead (1 m forward reach, 29 HP
// cap, no radial splash). Penetrating behavior rides the existing
// directional resolver (direct armor, first body, terrain blockers); these
// checks lock the card, the micro spawn, hover, a flat penetrating attack,
// a trench strike, and the ExplicitOnly weapon conditions.
internal static class SharkChecks
{
    static readonly AirMovement SharkCard =
        AirMovement.Read("../docs-rts/Units/Basic/Shark, Tiger Shark, s-UAS and OWA.md");

    const float TopSpeedMS = 150f / 3.6f;
    const int MaxDirectMhp = 29000;

    public static void Run()
    {
        SharkCardParity();
        MicroSpawn();
        HoverHold();
        PenetratingAttack();
        RotatedHullRay();
        TrenchStrike();
        WitnessPractice();
        CloseObliqueStrike();
        OwaWeaponConditions();
        Console.WriteLine("Shark checks passed, seed 1234. Card parity, micro spawn, hover, penetrating attack, Witness practice, short approach, weapon conditions.");
    }

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Shark: " + detail);
    }

    // The card is the contract: parser values must match the authored
    // stats, and the synced asset must carry them once the owner runs
    // OCP/Sync Unit Defs (no Unity on this machine, so the asset leg
    // skips with a notice until Shark.asset exists).
    static void SharkCardParity()
    {
        var movement = SharkCard;
        Require(movement.AirClass == "quad-plus", "card is quad-plus");
        Require(Math.Abs(movement.TopSpeedMS - TopSpeedMS) < 0.01f, "card top speed");
        Require(Math.Abs(movement.ForwardAcceleration - TopSpeedMS / 2f) < 0.01f, "card accel");
        Require(Math.Abs(movement.Braking - movement.ForwardAcceleration) < 0.001f, "legacy ground-brake fallback");
        Require(movement.MinSpeedMS == 0f, "quad has no minimum speed");
        Require(movement.TurnRadiusM == 0f, "card zero turn radius");
        Require(Math.Abs(movement.RotationDegS - 540f) < 0.001f, "card rotation");
        Require(Math.Abs(movement.MaxHeightM - 6000f) < 0.001f, "card ceiling");
        Require(Math.Abs(movement.MinFlightM - 1f) < 0.001f, "card flight floor");
        Require(movement.MinTakeoffM == 0f && movement.MinLandM == 0f, "card vertical takeoff/landing");
        Require(!movement.TakeoffAssist && movement.Detonates, "no assist, detonates");
        Require(!movement.Wings, "no wings");
        Require(Math.Abs(movement.LengthM - 0.22f) < 0.001f, "card length");
        Require(Math.Abs(movement.WidthM - 0.35f) < 0.001f, "card width");
        Require(Math.Abs(movement.HeightM - 0.11f) < 0.001f, "card height");
        Require(movement.Health == 3000 && movement.DirectArmor == 1000 && movement.BlastArmor == 1000, "card health/armor");
        const string assetPath = "Assets/_Project/Data/Units/Shark.asset";
        if (!File.Exists(assetPath))
        {
            Console.WriteLine("  Shark.asset not synced yet (run OCP/Sync Unit Defs in Unity); asset parity skipped.");
            return;
        }
        var lines = File.ReadAllLines(assetPath);
        CheckAsset(lines, "widthM", movement.WidthM, 0.001f);
        CheckAsset(lines, "lengthM", movement.LengthM, 0.001f);
        CheckAsset(lines, "heightM", movement.HeightM, 0.001f);
        CheckAsset(lines, "health", movement.Health, 0.5f);
        CheckAsset(lines, "topSpeedForwardMS", movement.TopSpeedMS, 0.01f);
        CheckAsset(lines, "minimumFlightHeightM", movement.MinFlightM, 0.001f);
        CheckAsset(lines, "rotationDegS", movement.RotationDegS, 0.001f);
        var airClass = Array.Find(lines, l => l.StartsWith("  airMovementClass:", StringComparison.Ordinal));
        Require(airClass != null && airClass.Contains("quad-plus"), "asset is quad-plus");
        var detonates = Array.Find(lines, l => l.StartsWith("  detonates:", StringComparison.Ordinal));
        Require(detonates != null && detonates.Contains("1"), "asset detonates");
        int primary = Array.IndexOf(lines, "  weapons:") + 1;
        Require(primary > 0 && lines[primary].Contains("ec83bce4e4eb4bd4bfec37f251cc663d"),
            "asset carries Small Shaped Charge in slot 1");
        var shape = Array.Find(lines, l => l.StartsWith("  prototypeVehicleShape:", StringComparison.Ordinal));
        Require(shape?.Trim() == "prototypeVehicleShape: 8", "asset uses the BlockyQuad prototype shape");
        Console.WriteLine("  Shark: card parity ok.");
    }

    static void CheckAsset(string[] lines, string key, float expected, float tolerance)
    {
        var line = Array.Find(lines, l => l.StartsWith("  " + key + ":", StringComparison.Ordinal));
        if (line == null) throw new InvalidOperationException("Shark: Shark.asset missing " + key);
        float actual = float.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);
        if (Math.Abs(actual - expected) > tolerance)
            throw new InvalidOperationException(
                "Shark: Shark.asset " + key + ": asset " + actual + ", card " + expected);
    }

    // Shark movement values from docs-rts/Units/Basic/Shark, Tiger Shark, s-UAS and OWA.md.
    // Directional warhead values from the Small Shaped Charge card (1 m reach, 29 HP cap, no splash).
    internal static SpawnArgs SharkArgs(float x, float z, float alt, int side = 0)
    {
        return new SpawnArgs
        {
            x = x, z = z, yaw = 0f, side = side,
            domain = DirectFireDomain.Aircraft,
            hp = 3000, radius = 0.175f, hitboxWidth = 0.35f, hitboxLength = 0.22f, topY = 0.11f,
            topSpeed = TopSpeedMS, forwardAcceleration = TopSpeedMS / 2f, braking = TopSpeedMS / 2f,
            reverseSpeed = 0f, rotRadS = 540f * MathF.PI / 180f, turnRadius = 0f,
            airClass = AirMovementClass.QuadPlus, minFlightHeightM = 1f,
            maxHeightM = 6000f, minSpeedMS = 0f, minTakeoffDistanceM = 0f,
            minLandingDistanceM = 0f,
            detonates = true, warheadForwardReachCm = 100, warheadMaxDirectMhp = MaxDirectMhp,
            warheadBlastMhp = 0, warheadFragMhp = 0, warheadLethalCm = 0, warheadCasualtyCm = 0,
            preferredHeight = PreferredHeight.Low, spawnAltM = alt
        };
    }

    static SpawnArgs GroundTank(float x, float z, int side, int hp = 180000, int direct = 14000, int blast = 24000)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Vehicle,
            hp = hp, radius = 2f, hitboxWidth = 4f, hitboxLength = 7f, topY = 2f,
            topSpeed = 10f, forwardAcceleration = 5f, braking = 5f, rotRadS = 1f,
            armorDirect = direct, armorBlast = blast
        };
    }

    static SpawnArgs HoldInfantry(float x, float z, int side, int hp = 10000)
    {
        return new SpawnArgs
        {
            x = x, z = z, side = side, domain = DirectFireDomain.Infantry,
            locomotion = LocomotionClass.Leg,
            hp = hp, radius = 0.5f, hitboxWidth = 0.5f, hitboxLength = 0.45f, topY = 2f,
            topSpeed = 2.5f, forwardAcceleration = 5f, braking = 8f, rotRadS = 1f,
            armorDirect = 0, armorBlast = 0
        };
    }

    // F-040 step 1 (already checked): the sim spawns the 0.35 m micro
    // airframe with its card hitbox and health intact.
    static void MicroSpawn()
    {
        var sim = GameplaySim.Flat(500, 500, 1234, 4);
        int shark = sim.Spawn(SharkArgs(250, 250, 10));
        Require(sim.View.IsAlive(shark), "micro shark spawns alive");
        Require(sim.View.HP(shark) == 3000, "micro shark keeps card health");
        var pose = sim.Pose(shark);
        Require(Math.Abs(pose.x - 250f) < 0.01f && Math.Abs(pose.z - 250f) < 0.01f, "micro spawn holds position");
        Require(Math.Abs(sim.View.AltitudeAGL(shark) - 10f) < 0.05f, "micro spawn holds altitude");
        Require(!sim.View.IsLanded(shark), "micro spawn is airborne");
        Console.WriteLine("  micro spawn: 0.35 m airframe alive at 10 m AGL with 3000 milli-HP.");
    }

    static void HoverHold()
    {
        // Starting on HoldFire with no orders, the micro quad holds
        // position and altitude with ~zero vertical speed.
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        int shark = sim.Spawn(SharkArgs(1000, 1000, 250));
        Require(sim.Order(shark, UnitOrder.HoldFire) == CommandResult.Accepted, "hover hold");
        float drift = 0f;
        for (int t = 0; t < 300; t++)
        {
            sim.Step(1);
            var u = sim.Pose(shark);
            drift = Math.Max(drift, MathF.Sqrt((u.x - 1000f) * (u.x - 1000f) + (u.z - 1000f) * (u.z - 1000f)));
        }
        var end = sim.Pose(shark);
        Require(drift < 5f, "hover drift < 5 m, got " + drift);
        Require(Math.Abs(sim.View.AltitudeAGL(shark) - 250f) < 3f, "hover holds band");
        Require(sim.View.AirSpeed(shark) < 1.5f, "hover settles vertical speed");
        Require(end.id == shark, "hover keeps unit alive");
        Console.WriteLine($"  hover: drift {drift:F2} m, AGL {sim.View.AltitudeAGL(shark):F2} m.");
    }

    // F-040 penetrating explosives + flat attack: the directional jet hits
    // the aimed tank inside 6 m and within its 29 HP cap, uses direct
    // armor, and leaves the off-axis units untouched (no radial splash).
    static void PenetratingAttack()
    {
        int hit = Fire(0);
        Require(hit > 0 && hit <= MaxDirectMhp, "directional jet penetrates within its cap, damage=" + hit);
        Require(Fire(5000) == hit - 5000, "jet uses direct armor");
        Require(Fire(14000) == 0, "Iron Curtain armor can absorb a confirmed jet hit");
        Console.WriteLine($"  penetrating attack: jet damage {hit / 1000f:F3} HP through armor, no splash.");
    }

    static int Fire(int directArmor)
    {
        const int health = 100000;
        var sim = GameplaySim.Flat(2000, 2000, 1234, 8);
        sim.world.TraceAirDetonations = true;
        int tank = sim.Spawn(GroundTank(1000, 1000, 1, health, directArmor, 99999));
        int beside = sim.Spawn(GroundTank(1100, 1000, 1, health, 0, 0));
        int behind = sim.Spawn(GroundTank(900, 900, 1, health, 0, 0));
        var args = SharkArgs(1000, 400, 30);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int shark = sim.Spawn(args);
        Require(sim.Order(shark, UnitOrder.Chase, target: tank) == CommandResult.Accepted, "shark chase");
        bool detonated = false;
        double miss = double.PositiveInfinity;
        for (int t = 0; t < 600; t++)
        {
            sim.Step(1);
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated && e.unitId == shark)
                {
                    detonated = true;
                    miss = Math.Sqrt((e.x - 1000) * (e.x - 1000) + (e.z - 1000) * (e.z - 1000));
                    var trace = e.detonation ?? throw new InvalidOperationException("Missing Shark detonation trace.");
                    Require(trace.cause == AirDetonationCause.Unit && trace.contactUnitId == tank &&
                        trace.rayUnitId == tank && trace.directArmorMhp == directArmor &&
                        trace.hpLostMhp == health - sim.View.HP(tank),
                        "trace distinguishes hull contact, ray hit, and armor absorption");
                }
            if (!sim.View.IsAlive(shark) && detonated) break;
        }
        Require(detonated, "shark dive detonates");
        Require(!sim.View.IsAlive(shark), "shark consumed");
        Require(miss <= 6.0, "shark hits inside 6 m, miss=" + miss);
        Require(sim.View.HP(beside) == health && sim.View.HP(behind) == health, "no radial splash");
        return health - sim.View.HP(tank);
    }

    static void RotatedHullRay()
    {
        const long one = 1L << 30;
        const long diagonal = 759250125; // cos(45°) in Q30
        var bodies = new[]
        {
            new SimBody { x = 11000, z = 12000, hw = 1800, hl = 3430, topY = 2260 }
        };
        var grid = new SimGrid
        {
            cell = 12000, nx = 2, nz = 2,
            cellStart = new int[5], cellCursor = new int[4], cellEntries = new int[4], overflow = new int[1]
        };
        var ray = new SimShot
        {
            ox = 14000, oy = 1000, oz = 9500, dz = one, maxDistMm = 1000, excludeIndex = -1
        };
        Check(-1, 1000);
        bodies[0].yawSinQ30 = -one;
        Check(0, 700); // The rotated face extends into the adjacent grid cell.
        ray.ox = 14432;
        Check(-1, 1000);
        bodies[0].yawSinQ30 = bodies[0].yawCosQ30 = diagonal;
        ray.ox = 13000;
        ray.oz = 11000;
        Check(0, 454);
        Console.WriteLine("  hull rays: brute and grid agree on facing, oblique contact, and edge miss.");

        void Check(int bodyIndex, long distanceMm)
        {
            SimDirectResolve.BuildGrid(bodies, 1, ref grid);
            var bruteRng = new SimXorShift(1234);
            var gridRng = bruteRng;
            var brute = SimDirectResolve.ResolveBrute(ray, bodies, 1, null, 500000, false, ref bruteRng);
            var indexed = SimDirectResolve.ResolveGrid(ray, bodies, 1, null, grid, 500000, false, ref gridRng);
            Require(brute.BodyIndex == bodyIndex && Math.Abs(brute.DistanceMm - distanceMm) <= 2,
                $"rotated hull ray expected body {bodyIndex} at {distanceMm} mm; got {brute.BodyIndex} at {brute.DistanceMm} mm");
            Require(indexed.BodyIndex == brute.BodyIndex && indexed.DistanceMm == brute.DistanceMm,
                "rotated hull grid agrees with brute");
        }
    }

    // F-040 trench step with the two F-046 postures and the same approach.
    static void TrenchStrike()
    {
        TrenchStrike(UnitOrder.Idle, -1.64f);
        TrenchStrike(UnitOrder.HoldFire, -3f);
    }

    static void TrenchStrike(UnitOrder posture, float baseY)
    {
        var sim = GameplaySim.TrenchRat(1234, 8);
        int infantry = sim.Spawn(HoldInfantry(350.5f, 298.5f, 1));
        var args = SharkArgs(350, 100, 30);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int shark = sim.Spawn(args);
        Require(sim.Order(infantry, posture) == CommandResult.Accepted, "trench infantry posture accepted");
        for (int t = 0; t < 20; t++) sim.Step(1);
        Require(Math.Abs(sim.View.BaseY(infantry) - baseY) < 0.01f,
            "infantry reaches its ordered trench height, basey=" + sim.View.BaseY(infantry));
        Require(sim.Order(shark, UnitOrder.Chase, target: infantry) == CommandResult.Accepted, "shark trench chase");
        bool detonated = false;
        float minAgl = float.MaxValue;
        float cruiseSpeed = 0f;
        float entrySpeed = float.NaN;
        for (int t = 0; t < 900; t++)
        {
            sim.Step(1);
            if (sim.View.IsAlive(shark))
            {
                minAgl = Math.Min(minAgl, sim.View.AltitudeAGL(shark));
                float range = 298.5f - sim.Pose(shark).z;
                if (range > 60f) cruiseSpeed = Math.Max(cruiseSpeed, sim.View.AirSpeed(shark));
                if (range is >= 1f and <= 4f) entrySpeed = sim.View.AirSpeed(shark);
            }
            foreach (var e in sim.world.AirEvents)
                if (e.kind == AirEventKind.Detonated && e.unitId == shark)
                {
                    detonated = true;
                    Console.WriteLine($"  boom t={t} at {e.x:F1},{e.z:F1} y={e.y:F1} pitch={e.pitch:F2}");
                }
            if (!sim.View.IsAlive(shark) && detonated) break;
        }
        Require(detonated, "shark detonates on the trench target");
        Require(!sim.View.IsAlive(shark), "shark consumed in the trench strike");
        int hp = sim.View.HP(infantry);
        Require(posture == UnitOrder.Idle ? hp < 10000 : hp == 10000, $"trench infantry {posture}, HP {hp}");
        Require(cruiseSpeed >= 20f && entrySpeed <= 10f, "Lowest Shark brakes on the trench approach");
        Console.WriteLine($"  trench strike against {posture}: min AGL {minAgl:F2} m, infantry HP {hp}.");
    }

    static void WitnessPractice()
    {
        const uint seed = 1234;
        var document = AuthoredMap.Parse(File.ReadAllText("Assets/_Project/Data/Maps/Resources/OcpMaps/Crucible.txt"));
        var world = WitnessPracticePlan.BuildWorld(document, seed, 16, out var paint);
        world.TraceAirDetonations = true;
        var sim = new GameplaySim(world, new SimTerrainQueries(world, paint.Width, paint.Height, paint), paint, null);
        var match = new MatchRunner(world);
        var targets = new int[WitnessPracticePlan.InfantryCount];
        var sharks = new int[WitnessPracticePlan.SharkCount];
        var leftTankArgs = GroundTank(4950, 5050, 1);
        leftTankArgs.hitboxWidth = 3.6f;
        leftTankArgs.hitboxLength = 6.86f;
        leftTankArgs.topY = 2.26f;
        leftTankArgs.yaw = -MathF.PI * 0.5f;
        var rightTankArgs = leftTankArgs;
        rightTankArgs.x = 5050;
        // Measure the hit separately from the Iron Curtain's random damage and armor roll.
        leftTankArgs.armorDirect = rightTankArgs.armorDirect = 0;
        int leftTank = sim.Spawn(leftTankArgs), rightTank = sim.Spawn(rightTankArgs);
        int leftShark = sim.Spawn(SharkArgs(5590, 4580, 50));
        int rightShark = sim.Spawn(SharkArgs(5600, 4580, 50));
        match.IssueOrder(leftTank, UnitOrder.HoldFire);
        match.IssueOrder(rightTank, UnitOrder.HoldFire);
        match.IssueOrder(leftShark, UnitOrder.HoldFire);
        match.IssueOrder(rightShark, UnitOrder.HoldFire);
        for (int i = 0; i < targets.Length; i++)
        {
            float x = WitnessPracticePlan.LaneX(i);
            float z = WitnessPracticePlan.InfantryZ(i);
            Require(world.GetSurface((int)MathF.Round(x * 100f), (int)MathF.Round(z * 100f)).ElevationCm == -300,
                "practice infantry spawn inside the trench on its floor");
            Require(i < sharks.Length ? z < WitnessPracticePlan.TrenchCenterZ : z > WitnessPracticePlan.TrenchCenterZ,
                "visible infantry are on the Shark side and reserves are on the far side");
            targets[i] = sim.Spawn(HoldInfantry(x, z, 1));
            match.IssueOrder(targets[i], i < sharks.Length ? UnitOrder.Idle : UnitOrder.HoldFire);
        }
        for (int i = 0; i < sharks.Length; i++)
        {
            sharks[i] = sim.Spawn(SharkArgs(WitnessPracticePlan.LaneX(i), WitnessPracticePlan.SharkZ,
                WitnessPracticePlan.SharkAltitude));
            if (i % 2 == 1) match.IssueAirPreference(sharks[i], PreferredHeight.AsLowAsPossible);
            match.IssueOrder(sharks[i], UnitOrder.HoldFire);
        }
        match.Advance(10f);
        Require(sharks.All(id => sim.View.IsAlive(id) && sim.View.GetOrder(id) == UnitOrder.HoldFire),
            "practice Sharks start alive on Hold Fire");
        for (int i = 0; i < targets.Length; i++)
        {
            int id = targets[i];
            bool inStrikeLane = i < sharks.Length;
            float expectedBase = inStrikeLane ? -1.64f : -3f;
            Require(sim.View.HP(id) == 10000 && sim.View.GetOrder(id) == (inStrikeLane ? UnitOrder.Idle : UnitOrder.HoldFire) &&
                Math.Abs(sim.View.BaseY(id) - expectedBase) <= 0.01f, "practice infantry reach their trench postures");
        }

        for (int i = 0; i < sharks.Length; i++)
        {
            int attacker = sharks[i], target = targets[i];
            bool lowest = i % 2 == 1;
            if (lowest)
                Require(Math.Abs(sim.View.AltitudeAGL(attacker) - 1f) <= 0.1f, "Lowest strike starts at deck clearance");
            match.IssueOrder(attacker, UnitOrder.Chase, target: target);
            var impact = RequireDetonation(attacker, 20f);
            Console.WriteLine($"  practice lane {i}: ({impact.x:F2}, {impact.y:F2}, {impact.z:F2}) pitch {impact.pitch:F2}, target HP {sim.View.HP(target)}.");
            Require(sim.View.HP(target) < 10000, "practice lane damages its target: " + i);
            Require(targets.Skip(i + 1).All(id => sim.View.HP(id) == 10000), "practice leaves reserve targets intact");
        }

        // Replay oblique approaches to the two spare tank positions from
        // a settled Low hover, exercising both UI attack orders.
        var leftPose = sim.Pose(leftTank);
        match.IssueOrder(leftShark, UnitOrder.AttackGround, leftPose.x, leftPose.z);
        CheckTankImpact(leftShark, leftTank);
        match.IssueOrder(rightShark, UnitOrder.Chase, target: rightTank);
        CheckTankImpact(rightShark, rightTank);

        AirEvent RequireDetonation(int attacker, float seconds)
        {
            var impacts = new List<AirEvent>();
            void Record(float _)
            {
                foreach (var e in world.AirEvents)
                    if (e.unitId == attacker && e.kind == AirEventKind.Detonated)
                        impacts.Add(e);
            }
            match.AfterTick += Record;
            match.Advance(seconds);
            match.AfterTick -= Record;
            Require(impacts.Count == 1 && !sim.View.IsAlive(attacker), "practice Shark detonates once: " + attacker);
            return impacts[0];
        }

        void CheckTankImpact(int shark, int target)
        {
            var impact = RequireDetonation(shark, 50f);
            var pose = sim.Pose(target);
            float dx = impact.x - pose.x, dz = impact.z - pose.z;
            float miss = MathF.Sqrt(dx * dx + dz * dz);
            int damage = 180000 - sim.View.HP(target);
            var trace = impact.detonation ?? throw new InvalidOperationException("Missing Witness detonation trace.");
            Console.WriteLine($"  Crucible tank strike: {trace.cause}, contact unit {trace.contactUnitId}, "
                + $"pitch {impact.pitch * 180f / MathF.PI:F1}°, ray unit {trace.rayUnitId} "
                + $"at {trace.rayResult.DistanceMm} mm, {damage / 1000f:F3} HP, {miss:F2} m from center.");
            Require(miss <= 4f && damage > 0 && damage <= MaxDirectMhp, "Crucible strike reaches the tank");
            Require(trace.rayUnitId == target && trace.hpLostMhp == damage &&
                trace.ray.maxDistMm == 1000 && trace.rayResult.DistanceMm < trace.ray.maxDistMm,
                "Witness trace reports the ray victim, reach, and HP loss");
        }
    }

    static void CloseObliqueStrike()
    {
        // A close order can bring the swept body into contact while the nose is still turning.
        foreach (float altitude in new[] { 1f, 1.9f })
        {
            var sim = GameplaySim.Flat(300, 300, 1234, 4);
            int target = sim.Spawn(HoldInfantry(150, 150, 1));
            int shark = sim.Spawn(SharkArgs(160, 160, altitude));
            Require(sim.Order(target, UnitOrder.HoldFire) == CommandResult.Accepted, "close target holds");
            Require(sim.Order(shark, UnitOrder.Chase, target: target) == CommandResult.Accepted, "close oblique chase");
            int detonations = 0;
            for (int tick = 0; tick < 40; tick++)
            {
                detonations += sim.world.AirEvents.Count(e => e.unitId == shark && e.kind == AirEventKind.Detonated);
                sim.Step();
            }
            Require(detonations == 1 && !sim.View.IsAlive(shark) && sim.View.HP(target) < 10000,
                $"short oblique strike from {altitude:F1} m damages infantry");
        }
        Console.WriteLine("  short oblique strikes: both starts damaged infantry within 4 s.");
    }

    // Attack Move triggers the terminal payload in the default engagement mode.
    // The same default still forbids an unprompted dive on Idle.
    static void OwaWeaponConditions()
    {
        var march = GameplaySim.Flat(2000, 2000, 1234, 8);
        int foe = march.Spawn(GroundTank(1000, 1000, 1, direct: 0));
        var args = SharkArgs(1000, 400, 30);
        args.preferredHeight = PreferredHeight.AsLowAsPossible;
        int shark = march.Spawn(args);
        Require(march.Order(shark, UnitOrder.AttackMove, 1000, 1600) == CommandResult.Accepted, "shark attack move");
        bool detonated = false;
        for (int t = 0; t < 500 && !detonated; t++)
        {
            march.Step();
            detonated = march.world.AirEvents.Any(e => e.unitId == shark && e.kind == AirEventKind.Detonated);
        }
        Require(detonated && !march.View.IsAlive(shark) && march.View.HP(foe) < 180000,
            "explicit Attack Move detonates the Shark and damages the tank within 500 ticks");

        var idle = GameplaySim.Flat(2000, 2000, 1234, 8);
        int near = idle.Spawn(GroundTank(520, 500, 1));
        int holder = idle.Spawn(SharkArgs(500, 500, 30));
        idle.Step(200);
        Require(idle.View.IsAlive(holder), "explicit-only idles next to the enemy");
        Require(idle.View.HP(near) == 180000, "explicit-only holds fire on idle");
        Require(!idle.world.AirEvents.Any(e => e.kind == AirEventKind.Detonated), "idle fires no warhead");
        Console.WriteLine("  weapon conditions: Attack Move damages the tank and default Idle holds fire.");
    }
}
