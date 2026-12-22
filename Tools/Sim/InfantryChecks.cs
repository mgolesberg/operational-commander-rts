using System;
using System.IO;
using OCP;
using Sim.Core;
using Sim.Protocol;

internal static class InfantryChecks
{
    const uint Seed = 1234;
    const int Health = 10000;
    const float Speed = 2.5f;
    const float Acceleration = 1.25f;
    static readonly Command[] NoCommands = Array.Empty<Command>();
    static readonly SlotArgs Rifle = new SlotArgs
        { damage = 29000, period = .1f, maxRange = 200f, accuracy1m2At500M = .34f };

    internal static void Run()
    {
        SprintRoute();
        SprintBraking();
        SprintWeaponsAndAutocast();
        SprintChaseAutocast();
        MoveArrivalHoldsFire();
        WoundThresholds();
        CriticalOutcomes();
        Console.WriteLine("Infantry checks passed at seed 1234. Sprint commands, cooldown, replay, move arrival holds fire, wound thresholds, all six critical outcomes and recovery.");
    }

    // A quiet Move that finishes with nothing queued anchors Hold Fire
    // (the air rule since ClassCoverage), not Idle. A queued second leg
    // still runs on, and PriorityMove still idles so the firing move keeps
    // its old arrival.
    static void MoveArrivalHoldsFire()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 3);
        int mover = sim.Spawn(Grunt(20f)), queued = sim.Spawn(Grunt(30f)), priority = sim.Spawn(Grunt(40f));
        Require(sim.Order(mover, UnitOrder.Move, 20f, 80f) == CommandResult.Accepted, "move order");
        Require(sim.Order(queued, UnitOrder.Move, 30f, 60f) == CommandResult.Accepted, "first leg");
        Require(sim.Order(queued, UnitOrder.Move, 30f, 80f, queue: true) == CommandResult.Accepted, "queued second leg");
        Require(sim.Order(priority, UnitOrder.PriorityMove, 40f, 80f) == CommandResult.Accepted, "priority move");
        int guard = 0;
        while (sim.View.GetOrder(mover) == UnitOrder.Move && guard++ < 600)
            sim.Step();
        var arrived = sim.Pose(mover);
        Require(sim.View.GetOrder(mover) == UnitOrder.HoldFire && Math.Abs(arrived.z - 80f) < 3f,
            "final-leg move arrival holds fire at the destination");
        guard = 0;
        while (sim.View.GetOrder(priority) == UnitOrder.PriorityMove && guard++ < 600)
            sim.Step();
        Require(sim.View.GetOrder(priority) == UnitOrder.Idle, "priority move still idles on arrival");
        guard = 0;
        while (sim.View.GetOrder(queued) == UnitOrder.Move && sim.Pose(queued).z < 59f && guard++ < 600)
            sim.Step();
        var mid = sim.Pose(queued);
        Require(mid.z >= 59f && sim.View.GetOrder(queued) == UnitOrder.Move,
            "queued leg runs on instead of holding fire mid-route");
        guard = 0;
        while (sim.View.GetOrder(queued) == UnitOrder.Move && guard++ < 600)
            sim.Step();
        var end = sim.Pose(queued);
        Require(sim.View.GetOrder(queued) == UnitOrder.HoldFire && Math.Abs(end.z - 80f) < 3f,
            "queued route holds fire after its final leg");
        Console.WriteLine($"  move arrival: holds fire at z={arrived.z:F1}, queued route ends at z={end.z:F1}.");
    }

    static SpawnArgs Grunt(float x, float z = 40f) => new SpawnArgs
    {
        x = x, z = z, hp = Health, radius = .25f, topY = 2f, locomotion = LocomotionClass.Leg,
        topSpeed = Speed, forwardAcceleration = Acceleration, braking = 8.333333f
    };

    static Command Ability(int unit, CommandKind kind, uint sequence = 0, int value = 0, byte player = 0) =>
        new Command(player, sequence, kind, (uint)unit, x: value);

    static Command Point(int unit, UnitOrder order, float x, float z, uint sequence = 0) =>
        new Command(0, sequence, CommandKind.GameplayOrder, (uint)unit, (int)(x * 100f), (int)(z * 100f),
            type: (ushort)order);

    static AbilityState Sprint(IGameplayOrderView view, int id)
    {
        Require(view.TryGetSprint(id, out var result), "sprint state on eligible unit");
        return result;
    }

    static void SprintRoute()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 3);
        int sprint = sim.Spawn(Grunt(20f)), control = sim.Spawn(Grunt(30f));
        var hull = Grunt(50f);
        hull.locomotion = LocomotionClass.Track;
        int vehicle = sim.Spawn(hull);
        var results = sim.world.Step(new[]
        {
            Ability(sprint, CommandKind.SetSprintAutocast, 0),
            Ability(sprint, CommandKind.Sprint, 1),
            Point(sprint, UnitOrder.Move, 20f, 80f, 2),
            Ability(control, CommandKind.SetSprintAutocast, 3),
            Point(control, UnitOrder.Move, 30f, 80f, 4)
        });
        foreach (var result in results)
            Require(result == CommandResult.Accepted, "manual sprint and independent move commands");
        Require(Sprint(sim.View, sprint).ActiveSeconds == 5f &&
            Sprint(sim.View, sprint).CooldownSeconds == 60f, "initial sprint and cooldown");
        Require(sim.world.Step(new[] { Ability(sprint, CommandKind.Sprint), Ability(vehicle, CommandKind.Sprint, 1),
            Ability(control, CommandKind.Sprint, player: 1) }).SequenceEqual(new[]
            { CommandResult.Invalid, CommandResult.Invalid, CommandResult.WrongPlayer }), "cooldown, vehicle and authority rejection");

        using var bytes = new MemoryStream();
        sim.world.WriteCheckpoint(bytes);
        bytes.Position = 0;
        var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
        Require(!Sprint(restored.Gameplay, sprint).Autocast, "autocast off after restore");
        float lastSprintZ = sim.Pose(sprint).z;
        int sprintArrival = 0, controlArrival = 0;
        for (int tick = 3; tick <= 600; tick++)
        {
            sim.Step();
            restored.Step(NoCommands);
            float z = sim.Pose(sprint).z;
            if (tick == 10)
                Require(Math.Abs((z - 40f) - 3f * (sim.Pose(control).z - 40f)) <= .02f, "triple acceleration");
            if (tick == 50)
                Require(Math.Abs(z - lastSprintZ - .75f) <= .01f, "7.5 m/s through tick 50");
            if (tick == 51)
                Require(Sprint(sim.View, sprint).ActiveSeconds == 0f &&
                    Math.Abs(z - lastSprintZ - .25f) <= .01f, "2.5 m/s on the first expired tick");
            if (sprintArrival == 0 && sim.View.GetOrder(sprint) == UnitOrder.HoldFire) sprintArrival = tick;
            if (controlArrival == 0 && sim.View.GetOrder(control) == UnitOrder.HoldFire) controlArrival = tick;
            if (tick == 600) Require(Sprint(sim.View, sprint).CooldownSeconds > 0f, "cooldown through tick 600");
            lastSprintZ = z;
        }
        Require(sprintArrival > 0 && sprintArrival < controlArrival, "sprint arrives first");
        Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()), "sprint checkpoint continuation");
        Require(sim.world.Step(new[] { Ability(sprint, CommandKind.Sprint) })[0] == CommandResult.Accepted,
            "sprint recharges on tick 601, exactly 60 seconds after activation");
        Console.WriteLine($"  40 m route: sprint {sprintArrival / 10f:0.0}s, control {controlArrival / 10f:0.0}s.");
    }

    static void SprintBraking()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 2);
        int sprint = sim.Spawn(Grunt(20f)), control = sim.Spawn(Grunt(30f));
        sim.world.Step(new[]
        {
            Ability(sprint, CommandKind.Sprint), Point(sprint, UnitOrder.Move, 20f, 100f, 1),
            Ability(control, CommandKind.SetSprintAutocast, 2), Point(control, UnitOrder.Move, 30f, 100f, 3)
        });
        sim.Step(29);
        float sprintStart = sim.Pose(sprint).z, controlStart = sim.Pose(control).z;
        sim.world.Step(new[] { Point(sprint, UnitOrder.Idle, 0f, 0f), Point(control, UnitOrder.Idle, 0f, 0f, 1) });
        sim.Step(2);
        float sprintStop = sim.Pose(sprint).z, controlStop = sim.Pose(control).z;
        Require(Math.Abs(sprintStop - sprintStart - 1.125f) <= .02f &&
            Math.Abs(controlStop - controlStart - .375f) <= .02f, "brake both units to rest within three ticks");
        sim.Step();
        Require(sim.Pose(sprint).z == sprintStop && sim.Pose(control).z == controlStop &&
            Sprint(sim.View, sprint).ActiveSeconds > 0f, "both stopped before Sprint expires");
        Console.WriteLine($"  Stop from top speed: {sprintStop - sprintStart:0.00} m sprinting, {controlStop - controlStart:0.00} m normally.");
    }

    static void SprintWeaponsAndAutocast()
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 10);
        var gun = Grunt(20f);
        gun.slots = new[] { Rifle };
        int direct = sim.Spawn(gun);
        var mortar = Grunt(30f);
        mortar.indirectRange = 100f;
        int indirect = sim.Spawn(mortar);
        sim.world.InstallIndirectWeapon(indirect, 0, new IndirectWeaponSettings
            { RangeMm = 100000, LethalUm = 1000000, CasualtyUm = 2000000, BlastMhp = 1000 }, 1);
        int automatic = sim.Spawn(Grunt(40f)), disabled = sim.Spawn(Grunt(50f));
        int exact = sim.Spawn(Grunt(60f)), shortMove = sim.Spawn(Grunt(70f));
        int queued = sim.Spawn(Grunt(80f)), idle = sim.Spawn(Grunt(90f));
        var leggedVehicle = Grunt(100f);
        leggedVehicle.domain = DirectFireDomain.Vehicle;
        int nonInfantry = sim.Spawn(leggedVehicle);
        var stopped = Grunt(110f);
        stopped.topSpeed = 0f;
        int immobile = sim.Spawn(stopped);
        sim.world.Step(new[]
        {
            Ability(direct, CommandKind.Sprint, 0), Point(direct, UnitOrder.AttackGround, 20f, 90f, 1),
            Ability(indirect, CommandKind.Sprint, 2), Point(indirect, UnitOrder.AttackGround, 30f, 90f, 3),
            Point(automatic, UnitOrder.PriorityMove, 40f, 60.01f, 4),
            Point(disabled, UnitOrder.Move, 50f, 90f, 5), Ability(disabled, CommandKind.SetSprintAutocast, 6),
            Point(exact, UnitOrder.Move, 60f, 60f, 7), Point(shortMove, UnitOrder.AttackMove, 70f, 59.99f, 8),
            Point(queued, UnitOrder.Move, 80f, 44f, 9),
            new Command(0, 10, CommandKind.GameplayOrder, (uint)queued, 8000, 9000, z: 1, type: (ushort)UnitOrder.Move),
            Point(nonInfantry, UnitOrder.Move, 100f, 90f, 11), Point(immobile, UnitOrder.Move, 110f, 90f, 12)
        });
        Require(Sprint(sim.View, automatic).ActiveSeconds == 5f, "fresh infantry autocast at 20.01 m");
        foreach (int id in new[] { disabled, exact, shortMove, queued, idle, nonInfantry, immobile })
            Require(Sprint(sim.View, id).CooldownSeconds == 0f, "no autocast for ineligible or inactive point moves");
        for (int tick = 1; tick <= 50; tick++)
        {
            Require(sim.View.FiredShots.Count == 0 && sim.world.IndirectLaunchCount == 0,
                $"direct and indirect weapons locked on sprint tick {tick}");
            if (tick < 50) sim.Step();
        }
        Require(Sprint(sim.View, queued).CooldownSeconds > 0f, "queued long move triggers after becoming active");
        sim.Step();
        Require(sim.View.FiredShots.Count == 1 && sim.world.IndirectLaunchCount == 1, "both weapons resume on expiration");
        Console.WriteLine("  Sprint weapon lock: zero direct or indirect shots on ticks 1–50, one of each on tick 51.");
    }

    static void SprintChaseAutocast()
    {
        foreach (var (targetZ, indirect, enabled, shouldSprint) in new[]
        {
            (259.99f, false, true, false),
            (260f, false, true, false),
            (260.01f, false, true, true),
            (235f, false, true, false),
            (260.01f, false, false, false),
            (160f, true, true, false),
            (160.01f, true, true, true),
        })
        {
            var sim = GameplaySim.Flat(120, 300, Seed, 2);
            var attacker = Grunt(40f);
            if (indirect) attacker.indirectRange = 100f;
            else attacker.slots = new[] { Rifle };
            int chaser = sim.Spawn(attacker);
            if (indirect)
                sim.world.InstallIndirectWeapon(chaser, 0, new IndirectWeaponSettings
                    { RangeMm = 100000, LethalUm = 1000000, CasualtyUm = 2000000, BlastMhp = 1000 }, 1);
            var defender = Grunt(40f, targetZ);
            defender.side = 1;
            int target = sim.Spawn(defender);
            var results = sim.world.Step(new[]
            {
                Ability(chaser, CommandKind.SetSprintAutocast, 0, value: enabled ? 1 : 0),
                new Command(0, 1, CommandKind.GameplayOrder, (uint)chaser, x: target, type: (ushort)UnitOrder.Chase)
            });
            foreach (var result in results)
                Require(result == CommandResult.Accepted, "chase and autocast commands accepted");
            var sprint = Sprint(sim.View, chaser);
            Require(sprint.ActiveSeconds == (shouldSprint ? 5f : 0f),
                $"chase Sprint at target Z {targetZ:0.00} m, indirect {indirect}, enabled {enabled}");
        }
        Console.WriteLine("  Chase Sprint: strict 20 m firing-range boundary for direct and indirect weapons.");
    }

    static float ShotSpread(int hp, int healing = 0)
    {
        var sim = GameplaySim.Flat(120, 120, Seed, 1);
        var unit = Grunt(40f);
        unit.slots = new[] { Rifle };
        int id = sim.world.SpawnGameplayUnit(unit, hp);
        if (healing > 0) sim.world.RestoreGameplayHealth(id, healing);
        sim.world.Step(new[] { Point(id, UnitOrder.AttackGround, 40f, 90f) });
        Require(sim.View.FiredShots.Count == 1, "first shot spread sample");
        return Math.Abs(sim.View.FiredShots[0].dx);
    }

    static void WoundThresholds()
    {
        int[] health = { Health, 5000, 4999, 2500, 2499 };
        float[] speedRatio = { 1f, 1f, .75f, .75f, .50f };
        float[] spreadRatio = { 1f, 1f, 1.25f, 1.25f, 1.50f };
        float freshSpread = ShotSpread(Health);
        Require(Math.Abs(ShotSpread(2499, 2501) / freshSpread - 1f) < .002f, "spread recovers at 50 percent");
        var sim = GameplaySim.Flat(120, 120, Seed, health.Length);
        for (int i = 0; i < health.Length; i++)
        {
            sim.world.SpawnGameplayUnit(Grunt(10f + i * 10f), health[i]);
            Require(Math.Abs(ShotSpread(health[i]) / freshSpread - spreadRatio[i]) < .002f, "spread at " + health[i]);
        }
        var orders = new Command[health.Length * 2];
        for (int i = 0; i < health.Length; i++)
        {
            orders[i * 2] = Ability(i, CommandKind.SetSprintAutocast, (uint)i * 2);
            orders[i * 2 + 1] = Point(i, UnitOrder.Move, 10f + i * 10f, 110f, (uint)i * 2 + 1);
        }
        sim.world.Step(orders);
        sim.Step(29);
        for (int i = 0; i < health.Length; i++)
        {
            float before = sim.Pose(i).z;
            sim.Step();
            Require(Math.Abs(sim.Pose(i).z - before - Speed * speedRatio[i] / 10f) <= .011f, "speed at " + health[i]);
        }
        Require(sim.View.HP(3) == 2500 && sim.View.HP(4) < 2499, "burn from first roll only below 25 percent");
        Require(sim.world.RestoreGameplayHealth(4, 2500 - sim.View.HP(4)) > 0, "heal to critical boundary");
        sim.Step(20);
        Require(sim.View.HP(4) == 2500, "burn clears at critical boundary");
        Require(sim.world.RestoreGameplayHealth(4, int.MaxValue) == 7500 && sim.View.HP(4) == Health, "healing caps at max");
        sim.Step(20);
        float recovered = sim.Pose(4).z;
        sim.Step();
        Require(Math.Abs(sim.Pose(4).z - recovered - .25f) <= .006f, "full speed after healing");
    }

    static void CriticalOutcomes()
    {
        const int samples = 48;
        var sim = GameplaySim.Flat(600, 120, Seed, samples);
        var rolls = new int[samples];
        var counts = new int[6];
        var rng = new SimXorShift(Seed);
        for (int i = 0; i < samples; i++)
        {
            var unit = Grunt(10f + i * 10f);
            unit.slots = new[] { Rifle, Rifle };
            sim.world.SpawnGameplayUnit(unit, 2499);
            rolls[i] = (int)(rng.NextQ30() * 6 / SimFixed.OneQ30);
            counts[rolls[i]]++;
        }
        foreach (int count in counts) Require(count > 0, "sample covers every crit outcome");
        sim.Step(10);
        using var saved = new MemoryStream();
        sim.world.WriteCheckpoint(saved);
        saved.Position = 0;
        var restored = Simulation.ReadCheckpoint(saved, sim.world.BaseTerrain);
        var commands = new Command[samples];
        for (int i = 0; i < samples; i++)
        {
            Require((sim.View.HP(i) < 2499) == (rolls[i] == 0), "only on-fire causes HP loss");
            var expected = rolls[i] switch
            {
                0 => CriticalCondition.OnFire,
                2 => CriticalCondition.WeaponBroken,
                5 => CriticalCondition.Lucky,
                _ => CriticalCondition.CriticalWounds
            };
            Require(sim.world.GetUnit(i).Critical == expected && restored.GetUnit(i).Critical == expected,
                "critical condition is exposed in live and restored snapshots");
            commands[i] = Point(i, UnitOrder.AttackGround, 10f + i * 10f, 90f, (uint)i);
        }
        sim.world.Step(commands);
        CheckWeapons(sim.View, rolls, healed: false);
        for (int i = 0; i < samples; i++)
        {
            sim.world.RestoreGameplayHealth(i, Health);
            var expected = rolls[i] == 5 ? CriticalCondition.Lucky : CriticalCondition.None;
            Require(sim.world.GetUnit(i).Critical == expected, "healing immediately clears indicator except Lucky");
        }
        sim.Step();
        CheckWeapons(sim.View, rolls, healed: true);

        // Damage the lucky units again after healing and compare their movement
        // against the normal critical penalty in the same world.
        var movement = new Command[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            if (rolls[i] == 5) sim.Damage(i, 7600);
            movement[i * 2] = Ability(i, CommandKind.SetSprintAutocast, (uint)i * 2);
            movement[i * 2 + 1] = Point(i, UnitOrder.Move, 10f + i * 10f, 110f, (uint)i * 2 + 1);
        }
        sim.world.Step(movement);
        sim.Step(30);
        for (int i = 0; i < samples; i++)
        {
            Require(sim.View.HP(i) == (rolls[i] == 5 ? 2400 : Health), "lucky persists after healing");
            Require(Math.Abs(sim.Pose(i).z - sim.Pose(0).z) <= .01f, "wounded lucky units move as fast as healed units");
        }

        var burn = GameplaySim.Flat(100, 100, Seed, 1);
        var smallUnit = Grunt(40f);
        smallUnit.hp = 3000;
        int burning = burn.world.SpawnGameplayUnit(smallUnit, 749);
        burn.Step(1780);
        Require(burn.View.IsAlive(burning), "3000 mHP unit survives 178 seconds");
        burn.Step(20);
        Require(!burn.View.IsAlive(burning) && burn.world.RestoreGameplayHealth(burning, Health) == 0,
            "fractional burn kills by 180 seconds and cannot be healed after death");
    }

    static void CheckWeapons(IGameplayOrderView view, int[] rolls, bool healed)
    {
        var slots = new int[rolls.Length];
        foreach (var shot in view.FiredShots) slots[shot.shooterId] |= 1 << shot.weaponSlot;
        for (int i = 0; i < rolls.Length; i++)
            Require(slots[i] == (!healed && rolls[i] == 2 ? 2 : 3), "only the first weapon breaks and healing restores it");
    }

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Infantry: " + detail);
    }
}
