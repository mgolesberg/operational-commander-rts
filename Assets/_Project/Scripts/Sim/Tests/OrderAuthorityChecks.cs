using System;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    // Unit controllability through the Sim command path (F-022): arrival on a
    // group order, sequential orders, direct-velocity override, and removal of
    // a member mid-order. Seed 1234 throughout.
    public static class OrderAuthorityChecks
    {
        private static readonly int[] Speeds = { 20000, 20000, 20000, 20000, 20000 };

        public static void Run(string csv)
        {
            var costs = new TerrainCosts(csv);
            ArrivalAndSequence(costs);
            OverrideAndRemoval(costs);
            Console.WriteLine("Sim order arrival, override and removal checks passed.");
        }

        private static GroupNavigationBinding Binding(TerrainCosts costs) =>
            new GroupNavigationBinding(costs, (x, y) => new TerrainProfile(GroundKind.Even),
                (loco, from, to) => true, Speeds);

        private static Simulation World(TerrainCosts costs)
        {
            var field = new Heightfield(1, 1, new short[201 * 201]);
            var world = new Simulation(8, field.WidthCm, field.HeightCm, 1234,
                new[] { new UnitType(100, 100, 200, 10, (ushort)Locomotion.Leg, true) }, field);
            world.BindGroupNavigation(Binding(costs));
            return world;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static string Hash(Simulation world) =>
            BitConverter.ToString(world.ComputeStateHash()).Replace("-", "");

        private static void StepUntilGone(Simulation world, byte player, int groupId, int cap)
        {
            int ticks = 0;
            while (ticks++ < cap)
            {
                world.Step(Array.Empty<Command>());
                if (world.GetGroupStatus(player, groupId) == GroupStatus.Gone) return;
            }
            throw new InvalidOperationException("Group order did not arrive.");
        }

        // A single unit arrives on a same-region order and a follow-up order
        // for another destination arrives too, proving sequential authority.
        private static void ArrivalAndSequence(TerrainCosts costs)
        {
            var world = World(costs);
            world.Step(new[] { new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000) });
            world.Step(new[] { new Command(0, 1, CommandKind.GroupMove, 1, 80000, 80000, 7) });
            StepUntilGone(world, 0, 7, 2000);
            Require(world.TryGetUnit(1, out UnitSnapshot first), "ordered unit survives arrival");
            Require(Math.Abs(first.X - 80000) <= 200 && Math.Abs(first.Y - 80000) <= 200,
                "arrival stops inside the order radius");
            world.Step(new[] { new Command(0, 2, CommandKind.GroupMove, 1, 20000, 70000, 8) });
            StepUntilGone(world, 0, 8, 2000);
            Require(world.TryGetUnit(1, out UnitSnapshot second), "unit survives its second order");
            Require(Math.Abs(second.X - 20000) <= 200 && Math.Abs(second.Y - 70000) <= 200,
                "sequential orders execute in turn");
        }

        // A direct velocity overrides group steering for one member and a
        // removal drops another; the rest still arrive. A twin world proves
        // the command stream decides the outcome deterministically.
        private static void OverrideAndRemoval(TerrainCosts costs)
        {
            string RunScenario()
            {
                var world = World(costs);
                world.Step(new[] {
                    new Command(0, 0, CommandKind.Spawn, x: 10000, y: 10000),
                    new Command(0, 1, CommandKind.Spawn, x: 11000, y: 10000),
                    new Command(0, 2, CommandKind.Spawn, x: 12000, y: 10000)
                });
                world.Step(new[] {
                    new Command(0, 3, CommandKind.GroupMove, 1, 80000, 80000, 7),
                    new Command(0, 4, CommandKind.GroupMove, 2, 80000, 80000, 7),
                    new Command(0, 5, CommandKind.GroupMove, 3, 80000, 80000, 7)
                });
                for (int i = 0; i < 20; i++) world.Step(Array.Empty<Command>());
                world.GetGroupCounts(0, 7, out int travelling, out _);
                Require(travelling == 3, "group holds three members");
                world.Step(new[] { new Command(0, 6, CommandKind.SetVelocity, 2, x: -20000) });
                world.Step(new[] { new Command(0, 7, CommandKind.Remove, 3) });
                StepUntilGone(world, 0, 7, 2000);
                Require(!world.TryGetUnit(3, out _), "removed member leaves the world");
                Require(world.TryGetUnit(2, out UnitSnapshot overridden), "overridden member survives");
                Require(overridden.X < 11000, "direct velocity wins over group steering");
                Require(world.TryGetUnit(1, out UnitSnapshot arrived), "remaining member arrives");
                Require(Math.Abs(arrived.X - 80000) <= 200 && Math.Abs(arrived.Y - 80000) <= 200,
                    "override and removal spare the rest of the group");
                return Hash(world);
            }
            Require(RunScenario() == RunScenario(), "order scenarios replay identically");
        }
    }
}
