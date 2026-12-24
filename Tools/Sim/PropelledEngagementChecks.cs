using System;
using System.IO;
using System.Linq;
using OCP;
using Sim.Core;
using Sim.Protocol;

internal static class PropelledEngagementChecks
{
    const uint Seed = 1234;
    const int Health = 180000;

    internal static void Run()
    {
        RangeBoundaries();
        ArtilleryOrders();
        AircraftTargetsAndReplay();
        TerminalPayloadOrders();
        Console.WriteLine("Propelled engagement passed at seed 1234. Range boundaries, explicit orders, aircraft filtering, terminal payloads and checkpoint continuation.");
    }

    static SpawnArgs Target(float x, float z, bool airborne = false) => new SpawnArgs
    {
        x = x, z = z, side = 1, hp = Health, radius = 2, topY = 2,
        domain = airborne ? DirectFireDomain.Aircraft : DirectFireDomain.Vehicle,
        airClass = airborne ? AirMovementClass.QuadPlus : AirMovementClass.None,
        spawnAltM = 15f, preferredHeight = PreferredHeight.Low
    };

    static int Gun(GameplaySim sim, bool canTargetAir = false)
    {
        int id = sim.Spawn(new SpawnArgs
        {
            x = 100, z = 100, hp = Health, radius = 1, topY = 2, indirectRange = 100,
            locomotion = LocomotionClass.Track, topSpeed = 5, forwardAcceleration = 5, braking = 5, rotRadS = 5
        });
        sim.world.InstallIndirectWeapon(id, 0, new IndirectWeaponSettings
        {
            RangeMm = 100000, RapidMs = 10000, CanTargetAir = canTargetAir,
            LethalUm = 1000000, CasualtyUm = 5000000, BlastMhp = 20000
        }, 10);
        return id;
    }

    static Command Control(int id, CommandKind kind, int value, uint sequence = 0, byte player = 0) =>
        new Command(player, sequence, kind, (uint)id, x: value);

    static Command Mode(int id, EngageMode mode, uint sequence = 0) =>
        Control(id, CommandKind.SetEngageMode, (int)mode, sequence);

    static Command Distance(int id, AutoEngageDistance range, uint sequence = 0) =>
        Control(id, CommandKind.SetAutoEngageDistance, (int)range, sequence);

    static void RangeBoundaries()
    {
        foreach (var (range, meters) in new[] { (AutoEngageDistance.Half, 50f),
            (AutoEngageDistance.ThreeQuarters, 75f), (AutoEngageDistance.Full, 100f) })
        foreach (float offset in new[] { -0.01f, 0f, 0.01f })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 2);
            int gun = Gun(sim);
            sim.Spawn(Target(100, 100 + meters + offset));
            Require(sim.View.TryGetEngagement(gun, out var mode, out var distance, out var hasDistance) &&
                hasDistance && mode == EngageMode.ExplicitOnly && distance == AutoEngageDistance.ThreeQuarters,
                "gun starts on Engage on Explicit Orders at 75%");
            sim.Step(20);
            Require(sim.world.IndirectLaunchCount == 0, "default Idle never launches");
            var commands = range == AutoEngageDistance.ThreeQuarters
                ? new[] { Mode(gun, EngageMode.AnyTarget) }
                : new[] { Mode(gun, EngageMode.AnyTarget), Distance(gun, range, 1) };
            Require(sim.world.Step(commands).ToArray().All(r => r == CommandResult.Accepted), "world applies the mode and range");
            sim.Step(19);
            Require(sim.world.IndirectLaunchCount == 0, "enabling Fire at Will waits for the next Idle check");
            sim.Step();
            Require(sim.world.IndirectLaunchCount == (offset <= 0f ? 1 : 0), $"{meters} m boundary at {offset:+0.00;-0.00;0.00} m");
        }
    }

    static void ArtilleryOrders()
    {
        foreach (var order in new[] { UnitOrder.HoldFire, UnitOrder.Move, UnitOrder.PriorityMove,
            UnitOrder.AttackMove, UnitOrder.Chase, UnitOrder.AttackGround })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 2);
            int gun = Gun(sim);
            int target = sim.Spawn(Target(100, 195));
            Require(sim.world.Step(new[] { Distance(gun, AutoEngageDistance.Half) })[0] == CommandResult.Accepted,
                "range can be stored while in explicit-only mode");
            Require(sim.Order(gun, order, 100, order == UnitOrder.AttackGround ? 195 : 225, target) == CommandResult.Accepted,
                "issued " + order);
            bool explicitAttack = order == UnitOrder.AttackMove || order == UnitOrder.Chase || order == UnitOrder.AttackGround;
            Require(sim.world.IndirectLaunchCount == (explicitAttack ? 1 : 0), order + " in explicit-only mode at 95 m");
            if (order == UnitOrder.AttackMove)
                Require(sim.View.GetOrderState(gun).holding, "Attack Move stops to use the primary at 95 m");
            if (explicitAttack) continue;
            sim.world.Step(new[] { Distance(gun, AutoEngageDistance.Full), Mode(gun, EngageMode.AnyTarget, 1) });
            sim.Step(20);
            Require(sim.world.IndirectLaunchCount == (order == UnitOrder.PriorityMove ? 1 : 0), order + " with Fire at Will");
        }
    }

    static void AircraftTargetsAndReplay()
    {
        foreach (bool canTargetAir in new[] { false, true })
        {
            var sim = GameplaySim.Flat(400, 400, Seed, 3);
            int gun = Gun(sim, canTargetAir);
            int aircraft = sim.Spawn(Target(100, 125, airborne: true));
            int ground = sim.Spawn(Target(100, 145));
            var results = sim.world.Step(new[]
            {
                Control(gun, CommandKind.SetAutoEngageDistance, 3),
                Control(gun, CommandKind.SetEngageMode, 1, sequence: 1, player: 1),
                Control(ground, CommandKind.SetEngageMode, 1, sequence: 2, player: 1)
            });
            Require(results.SequenceEqual(new[] { CommandResult.Invalid, CommandResult.WrongPlayer, CommandResult.Invalid }),
                "invalid range, wrong owner and unarmed unit are rejected");
            Require(sim.Order(gun, UnitOrder.Chase, target: aircraft) ==
                (canTargetAir ? CommandResult.Accepted : CommandResult.Invalid), "Chase obeys the aircraft capability");
            if (!canTargetAir)
            {
                sim.world.Step(new[] { Mode(gun, EngageMode.AnyTarget), Distance(gun, AutoEngageDistance.Half, 1) });
                sim.Step(38);
            }
            var shot = sim.world.IndirectLaunches.Single();
            Require(shot.Impact.Y == (canTargetAir ? 125000 : 145000) && shot.IsGroundBurst == !canTargetAir,
                "ground-only acquisition skips a closer aircraft and the opt-in can burst in the air");

            using var bytes = new MemoryStream();
            sim.world.WriteCheckpoint(bytes);
            bytes.Position = 0;
            var restored = Simulation.ReadCheckpoint(bytes, sim.world.BaseTerrain);
            Require(restored.Gameplay.TryGetEngagement(gun, out var mode, out var distance, out _) &&
                mode == (canTargetAir ? EngageMode.ExplicitOnly : EngageMode.AnyTarget) &&
                distance == (canTargetAir ? AutoEngageDistance.ThreeQuarters : AutoEngageDistance.Half),
                "both engagement settings survive checkpoint restore");
            for (int i = 0; i < 120; i++)
            {
                sim.Step();
                restored.Step(Array.Empty<Command>());
                Require(sim.world.IndirectImpacts.SequenceEqual(restored.IndirectImpacts), "in-flight burst type survives restore");
            }
            Require(restored.ComputeStateHash().AsSpan().SequenceEqual(sim.world.ComputeStateHash()) &&
                restored.Gameplay.HP(canTargetAir ? aircraft : ground) < Health,
                "continuation hashes match and the chosen target took damage");
        }
    }

    static void TerminalPayloadOrders()
    {
        foreach (var order in new[] { UnitOrder.Idle, UnitOrder.HoldFire, UnitOrder.Move, UnitOrder.PriorityMove,
            UnitOrder.AttackMove, UnitOrder.Chase, UnitOrder.AttackGround })
        {
            var sim = GameplaySim.Flat(2000, 2000, Seed, 3);
            int target = sim.Spawn(Target(1000, 1000));
            int aircraft = sim.Spawn(Target(1100, 500, airborne: true));
            int owa = sim.Spawn(new SpawnArgs
            {
                x = 1000, z = 400, hp = 10000, radius = 1f, topY = 1f, domain = DirectFireDomain.Aircraft,
                airClass = AirMovementClass.ForwardOnly, wings = true, spawnAltM = 130f,
                minSpeedMS = 20f, topSpeed = 51f, forwardAcceleration = 10f, braking = 8f, rotRadS = .5f,
                detonates = true, warheadBlastMhp = 268000, warheadLethalCm = 600, warheadCasualtyCm = 2400
            });
            Require(sim.View.TryGetEngagement(owa, out var mode, out _, out bool hasDistance) &&
                mode == EngageMode.ExplicitOnly && !hasDistance, "OWA shares the mode but has no artillery distance control");
            Require(sim.View.TryGetPropelledWeaponStatus(owa, 0, out int rounds, out int capacity, out long? wait) &&
                rounds == 1 && capacity == 1 && wait == 0, "OWA shows one ready payload");
            Require(sim.Order(owa, UnitOrder.Chase, target: aircraft) == CommandResult.Invalid,
                "ground-only OWA rejects an explicit aircraft target");
            bool explicitAttack = order == UnitOrder.AttackMove || order == UnitOrder.Chase || order == UnitOrder.AttackGround;
            if (!explicitAttack)
            {
                Require(sim.Order(owa, order, 800, 850) == CommandResult.Accepted, "OWA order " + order);
                sim.Step(20);
                Require(sim.View.IsAlive(owa) && sim.View.HP(target) == Health, "default OWA stays silent on " + order);
                Require(sim.world.Step(new[] { Mode(owa, EngageMode.AnyTarget) })[0] == CommandResult.Accepted,
                    "OWA mode changes via the same live command");
            }
            else
                Require(sim.Order(owa, order, 1000, 1000, target) == CommandResult.Accepted, "OWA order " + order);

            bool quiet = order == UnitOrder.HoldFire || order == UnitOrder.Move;
            sim.world.MeasureGameplayTicks = true;
            bool detonation = false;
            int tickBudget = order == UnitOrder.Idle ? 800 : 400;
            for (int tick = 0; tick < tickBudget && !detonation; tick++)
            {
                sim.Step();
                if (quiet)
                    Require(sim.world.LastGameplayTickTimings.PropelledTargetChecks == 0,
                        "terminal payload never checks targets on " + order);
                detonation = sim.world.AirEvents.Any(e => e.unitId == owa && e.kind == AirEventKind.Detonated);
            }
            Require(detonation != quiet, "terminal detonation on " + order);
            Require(sim.View.TryGetPropelledWeaponStatus(owa, 0, out _, out _, out _) == !detonation,
                "payload status remains available only while the aircraft survives");
            Require(sim.View.HP(aircraft) == Health, "closer aircraft is skipped by terminal acquisition");
            Require(sim.world.IndirectLaunchCount == 0, "terminal payload stays on the aircraft until contact");
        }
    }

    static void Require(bool passed, string detail)
    {
        if (!passed) throw new InvalidOperationException("Propelled engagement: " + detail);
    }
}
