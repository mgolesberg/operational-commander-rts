using System;
using System.Globalization;
using System.IO;
using OCP;
using Sim.Core;
using Sim.Protocol;

// F-045 hull-facing gate (seed 1234): idle and hold-fire units never turn
// the hull toward enemies; attack-move, chase and attack-ground only turn
// the hull when the primary mount cannot bear; frontal-armor tanks point
// their front plate at the targeted enemy while moving legs still steer the
// hull; the Battlestar card and def pivot in place.
internal static class RotationChecks
{
    const uint Seed = 1234;

    internal static void Run()
    {
        IdleHoldsHull();
        HoldFireHoldsHullAndSilent();
        AttackMoveTurnsForNarrowPrimary();
        AttackMoveFullTraverseHoldsHull();
        FrontalFacesThreat();
        FrontalAdvancesToPrimaryRange();
        PriorityMoveKeepsTravelHull();
        ChaseTurnsOnlyWhenNeeded();
        ChaseFixedMountTurns();
        AttackGroundTurnsOnlyWhenNeeded();
        FrontalFlagSurvivesCheckpoint();
        BattlestarPivotCard();
        Console.WriteLine("Rotation checks passed at seed 1234. Idle and hold-fire hulls hold still, narrow primaries turn the hull, full-traverse primaries do not, frontal tanks face threats, priority moves keep travel hulls, and the Battlestar pivots.");
    }

    // Narrow-primary gunner, yaw 0 (facing +Z/north). Frontal flag and arc
    // half-angle are parameters; 180 degrees is a full-traverse mount.
    static SpawnArgs Gunner(float x, float z, float yaw, bool frontal, float halfDeg, float range = 200f, float rate = 10f) => new SpawnArgs
    {
        x = x, z = z, yaw = yaw, side = 0, domain = DirectFireDomain.Vehicle,
        hp = 100000, radius = 2f, topY = 2f, locomotion = LocomotionClass.Track,
        topSpeed = 5f, forwardAcceleration = 2f, reverseAcceleration = 1f, braking = 5f,
        rotRadS = MathF.PI / 2f, turnRadius = 0f, frontalArmor = frontal,
        slots = new[] { new SlotArgs
        {
            damage = 1000, period = 1f, maxRange = range,
            accuracy1m2At500M = 1f, traverseHalfRad = halfDeg * MathF.PI / 180f,
            traverseRadS = rate, mountDirRad = 0f
        } }
    };

    static SpawnArgs Target(float x, float z) => new SpawnArgs
    {
        x = x, z = z, side = 1, domain = DirectFireDomain.Vehicle,
        hp = 100000, radius = 2f, topY = 2f, locomotion = LocomotionClass.Track,
        topSpeed = 5f, forwardAcceleration = 2f, braking = 5f, rotRadS = 1f
    };

    static void IdleHoldsHull()
    {
        // Flanking enemy outside the 22.5-degree primary arc: no hull turn,
        // and the turret cannot bear so nothing fires.
        var flanked = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = flanked.Spawn(Gunner(60f, 40f, 0f, frontal: false, halfDeg: 22.5f));
        flanked.Spawn(Target(110f, 40f));
        flanked.Step(30);
        var pose = flanked.Pose(gunner);
        Require(pose.yaw == 0f, "idle hull ignores a flanking enemy");
        Require(flanked.firedTotal == 0, "narrow idle turret cannot bear on a flanking enemy");
        // Enemy straight ahead: the turret engages, the hull still holds.
        var engaged = GameplaySim.Flat(120, 120, Seed, 4);
        int forward = engaged.Spawn(Gunner(60f, 40f, 0f, frontal: false, halfDeg: 22.5f));
        engaged.Spawn(Target(60f, 90f));
        engaged.Step(30);
        Require(engaged.Pose(forward).yaw == 0f, "idle hull holds while the turret fires ahead");
        Require(engaged.firedTotal > 0, "narrow idle turret engages ahead");
        Console.WriteLine($"  idle: flanked yaw {pose.yaw:F3}, ahead shots {engaged.firedTotal}.");
    }

    static void HoldFireHoldsHullAndSilent()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = sim.Spawn(Gunner(60f, 40f, 0f, frontal: false, halfDeg: 22.5f));
        sim.Spawn(Target(110f, 40f));
        sim.Spawn(Target(60f, 90f));
        Require(sim.Order(gunner, UnitOrder.HoldFire) == CommandResult.Accepted, "hold fire order");
        sim.Step(30);
        Require(sim.Pose(gunner).yaw == 0f, "hold-fire hull ignores enemies on both sides");
        Require(sim.firedTotal == 0, "hold fire stays silent with in-arc and flanking targets");
        Console.WriteLine("  hold fire: yaw holds, zero shots.");
    }

    static void AttackMoveTurnsForNarrowPrimary()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = sim.Spawn(Gunner(60f, 40f, 0f, frontal: false, halfDeg: 22.5f));
        sim.Spawn(Target(110f, 40f));
        Require(sim.Order(gunner, UnitOrder.AttackMove, 60f, 100f) == CommandResult.Accepted, "attack move order");
        sim.Step(30);
        var pose = sim.Pose(gunner);
        Require(sim.View.GetOrder(gunner) == UnitOrder.AttackMove, "attack move holds on contact");
        Require(pose.yaw > 0.9f && pose.yaw <= MathF.PI / 2f + 0.02f, "narrow primary turns the hull east");
        RequireBears(pose.yaw, MathF.PI / 2f, 22.5f, "turned hull brings the narrow primary to bear");
        Require(Math.Abs(pose.x - 60f) < 0.05f && Math.Abs(pose.z - 40f) < 0.05f, "pivot turning holds position");
        Require(sim.firedTotal > 0, "rotated hull lets the narrow primary fire");
        Console.WriteLine($"  attack move narrow: yaw {pose.yaw:F3}, shots {sim.firedTotal}.");
    }

    static void AttackMoveFullTraverseHoldsHull()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = sim.Spawn(Gunner(60f, 40f, 0f, frontal: false, halfDeg: 180f));
        sim.Spawn(Target(110f, 40f));
        Require(sim.Order(gunner, UnitOrder.AttackMove, 60f, 100f) == CommandResult.Accepted, "attack move order");
        sim.Step(30);
        Require(sim.Pose(gunner).yaw == 0f, "full-traverse primary holds the hull still");
        Require(sim.firedTotal > 0, "full-traverse turret engages without hull help");
        Console.WriteLine($"  attack move full traverse: yaw holds, shots {sim.firedTotal}.");
    }

    static void FrontalFacesThreat()
    {
        // Frontal tank with a full-traverse primary still turns its front
        // plate toward the threat, pivoting in place like the Battlestar.
        var sim = GameplaySim.Flat(120, 120, Seed, 4);
        int tank = sim.Spawn(Gunner(60f, 40f, 0f, frontal: true, halfDeg: 180f));
        sim.Spawn(Target(110f, 40f));
        Require(sim.Order(tank, UnitOrder.AttackMove, 60f, 100f) == CommandResult.Accepted, "attack move order");
        sim.Step(30);
        var pose = sim.Pose(tank);
        Require(Math.Abs(pose.yaw - MathF.PI / 2f) < 0.02f, "frontal tank faces the flanking threat");
        Require(Math.Abs(pose.x - 60f) < 0.05f && Math.Abs(pose.z - 40f) < 0.05f, "facing pivot holds position");
        Require(sim.firedTotal > 0, "facing tank engages");
        Console.WriteLine($"  frontal face: yaw {pose.yaw:F3}, shots {sim.firedTotal}.");
    }

    static void FrontalAdvancesToPrimaryRange()
    {
        // Primary range 50: the tank travels north until the enemy 80 m off
        // enters primary range, then holds and turns toward it.
        var sim = GameplaySim.Flat(200, 200, Seed, 4);
        int tank = sim.Spawn(Gunner(60f, 40f, 0f, frontal: true, halfDeg: 180f, range: 50f));
        sim.Spawn(Target(70f, 120f));
        Require(sim.Order(tank, UnitOrder.AttackMove, 60f, 180f) == CommandResult.Accepted, "attack move order");
        sim.Step(400);
        var pose = sim.Pose(tank);
        Require(pose.z > 65f && pose.z < 150f, "frontal tank advances, then holds short of the destination");
        Require(sim.View.GetOrder(tank) == UnitOrder.AttackMove, "frontal tank holds instead of marching past");
        float bearing = MathF.Atan2(70f - pose.x, 120f - pose.z);
        Require(Math.Abs(WrapPi(bearing - pose.yaw)) < 0.05f, "frontal tank turns toward the threat in primary range");
        Console.WriteLine($"  frontal advance: held at z={pose.z:F1} yaw={pose.yaw:F3} bearing={bearing:F3}.");
    }

    static void PriorityMoveKeepsTravelHull()
    {
        var sim = GameplaySim.Flat(200, 200, Seed, 4);
        int tank = sim.Spawn(Gunner(60f, 40f, 0f, frontal: true, halfDeg: 180f));
        sim.Spawn(Target(110f, 40f));
        Require(sim.Order(tank, UnitOrder.PriorityMove, 60f, 100f) == CommandResult.Accepted, "priority move order");
        sim.Step(30);
        var pose = sim.Pose(tank);
        Require(Math.Abs(pose.yaw) < 0.02f, "priority move keeps the travel hull past an enemy");
        Require(pose.z > 40f, "priority move advances under fire");
        Require(sim.firedTotal > 0, "priority move turret engages on the march");
        int tick = 30;
        for (; tick < 400 && sim.View.GetOrder(tank) == UnitOrder.PriorityMove; tick++)
            sim.Step();
        Require(sim.View.GetOrder(tank) == UnitOrder.Idle, "priority move idles on arrival");
        Require(Math.Abs(sim.Pose(tank).yaw) < 0.05f, "arrival keeps the travel hull under idle rules");
        Console.WriteLine($"  priority move: arrived tick {tick}, yaw {sim.Pose(tank).yaw:F3}.");
    }

    static void ChaseTurnsOnlyWhenNeeded()
    {
        // Narrow primary facing away from an explicit chase target: the hull
        // must turn to let the primary bear.
        var narrow = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = narrow.Spawn(Gunner(60f, 40f, MathF.PI, frontal: false, halfDeg: 22.5f));
        int target = narrow.Spawn(Target(60f, 90f));
        Require(narrow.Order(gunner, UnitOrder.Chase, target: target) == CommandResult.Accepted, "chase order");
        narrow.Step(30);
        float chaseYaw = narrow.Pose(gunner).yaw;
        Require(Math.Abs(chaseYaw - MathF.PI) > 1.0f, "chase turns a narrow hull toward the target");
        RequireBears(chaseYaw, 0f, 22.5f, "turned chase brings the narrow primary to bear");
        Require(narrow.firedTotal > 0, "turned chase engages the explicit target");
        // Full-traverse control: the hull never moves.
        var wide = GameplaySim.Flat(120, 120, Seed, 4);
        int steady = wide.Spawn(Gunner(60f, 40f, MathF.PI, frontal: false, halfDeg: 180f));
        int prey = wide.Spawn(Target(60f, 90f));
        Require(wide.Order(steady, UnitOrder.Chase, target: prey) == CommandResult.Accepted, "chase order");
        wide.Step(30);
        Require(Math.Abs(wide.Pose(steady).yaw - MathF.PI) < 0.0001f, "chase holds a hull its primary covers from");
        Require(wide.firedTotal > 0, "steady chase still engages");
        Console.WriteLine($"  chase: narrow yaw {chaseYaw:F3}, wide yaw {wide.Pose(steady).yaw:F3}.");
    }

    // A zero-slew mount is hull-aimed even with a full arc: the explicit
    // chase must turn the hull onto the target before the fixed turret fires.
    static void ChaseFixedMountTurns()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = sim.Spawn(Gunner(60f, 40f, MathF.PI, frontal: false, halfDeg: 180f, rate: 0f));
        int target = sim.Spawn(Target(60f, 90f));
        Require(sim.Order(gunner, UnitOrder.Chase, target: target) == CommandResult.Accepted, "chase order");
        sim.Step(40);
        float yaw = sim.Pose(gunner).yaw;
        Require(Math.Abs(yaw - MathF.PI) > 1.0f, "fixed-mount chase turns the hull onto the target");
        RequireBears(yaw, 0f, 0f, "aligned hull lets the fixed mount fire");
        Require(sim.firedTotal > 0, "aligned fixed mount engages the explicit target");
        Console.WriteLine($"  chase fixed mount: yaw {yaw:F3}, shots {sim.firedTotal}.");
    }

    static void AttackGroundTurnsOnlyWhenNeeded()
    {
        var narrow = GameplaySim.Flat(120, 120, Seed, 4);
        int gunner = narrow.Spawn(Gunner(60f, 40f, MathF.PI, frontal: false, halfDeg: 22.5f));
        Require(narrow.Order(gunner, UnitOrder.AttackGround, 60f, 90f) == CommandResult.Accepted, "attack ground order");
        narrow.Step(30);
        float groundYaw = narrow.Pose(gunner).yaw;
        Require(Math.Abs(groundYaw - MathF.PI) > 1.0f, "attack ground turns a narrow hull onto the point");
        RequireBears(groundYaw, 0f, 22.5f, "turned hull brings the narrow primary onto the point");
        var wide = GameplaySim.Flat(120, 120, Seed, 4);
        int steady = wide.Spawn(Gunner(60f, 40f, MathF.PI, frontal: false, halfDeg: 180f));
        Require(wide.Order(steady, UnitOrder.AttackGround, 60f, 90f) == CommandResult.Accepted, "attack ground order");
        wide.Step(30);
        Require(Math.Abs(wide.Pose(steady).yaw - MathF.PI) < 0.0001f, "attack ground holds a covered hull");
        Console.WriteLine($"  attack ground: narrow yaw {groundYaw:F3}, wide yaw {wide.Pose(steady).yaw:F3}.");
    }

    static void FrontalFlagSurvivesCheckpoint()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 2);
        int tank = sim.Spawn(Gunner(60f, 40f, 0f, frontal: true, halfDeg: 180f));
        sim.Step(5);
        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()), "frontal flag checkpoint round trip");
        Require(restored.Gameplay.GetOrder(tank) == UnitOrder.Idle, "restored order reads back");
        Console.WriteLine("  checkpoint: frontal flag round trip hashes match.");
    }

    static void BattlestarPivotCard()
    {
        Require(TurnRadius("../docs-rts/Units/Vehicles/Tank, Battlestar.md", "turn_radius_m::") == 0f, "battlestar card pivots in place");
        Require(TurnRadius("Assets/_Project/Data/Units/BattlestarTank.asset", "turnRadiusM:") == 0f, "battlestar def pivots in place");
        Require(TurnRadius("../docs-rts/Units/Vehicles/Tank, Iron Curtain.md", "turn_radius_m::") == 3f, "iron curtain card keeps its turn radius");
        Require(TurnRadius("Assets/_Project/Data/Units/IronCurtainTank.asset", "turnRadiusM:") == 3f, "iron curtain def keeps its turn radius");
        Console.WriteLine("  cards: battlestar 0 m, iron curtain 3 m, notes match defs.");
    }

    static float TurnRadius(string path, string key)
    {
        foreach (var line in File.ReadAllLines(path))
        {
            if (!line.TrimStart().StartsWith(key, StringComparison.Ordinal)) continue;
            string text = line.Substring(line.LastIndexOf(':') + 1).Split('#')[0].Trim();
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                return value;
            throw new InvalidOperationException($"{path}: unparsable turn radius '{text}'");
        }
        throw new InvalidOperationException($"{path}: missing turn radius");
    }

    // The hull turns the minimum: after settling, the bearing must sit
    // inside the primary arc (half arc plus the sim's aim tolerance, with a
    // hair of float slack for the microdegree round trip).
    static void RequireBears(float yaw, float bearing, float halfDeg, string detail)
    {
        float rel = Math.Abs(WrapPi(bearing - yaw));
        float allow = halfDeg * MathF.PI / 180f + 0.035f + 0.005f;
        Require(rel <= allow, detail + $" (residual {rel:F4} rad)");
    }

    static float WrapPi(float a)
    {
        while (a > MathF.PI) a -= MathF.PI * 2f;
        while (a <= -MathF.PI) a += MathF.PI * 2f;
        return a;
    }

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Rotation: " + detail);
    }
}
