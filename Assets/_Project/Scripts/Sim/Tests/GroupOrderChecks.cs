using System;
using System.Collections.Generic;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    // Authoritative group orders through the normal movement tick (F-017).
    // Shared routes, per-member steering, cross-group occupancy, terrain
    // revision invalidation and checkpoint continuation, all on seed 1234.
    public static class GroupOrderChecks
    {
        private static readonly int[] Speeds = { 20000, 20000, 20000, 20000, 20000 };

        public static void Run(string csv)
        {
            var costs = new TerrainCosts(csv);
            SeamTraversal(costs);
            CrossGroupOccupancy(costs);
            StaleRebuild(costs);
            CheckpointContinuation(costs);
            TrenchTraversal(costs);
            Console.WriteLine("Group orders, shared routes, occupancy, invalidation and continuation passed.");
        }

        private static GroupNavigationBinding Binding(TerrainCosts costs) =>
            new GroupNavigationBinding(costs, (x, y) => new TerrainProfile(GroundKind.Even),
                (loco, from, to) => true, Speeds);

        private static Heightfield Flat(int tilesX, int tilesY) =>
            new Heightfield(tilesX, tilesY, new short[checked(tilesX * Heightfield.SamplesPerTile + 1) *
                checked(tilesY * Heightfield.SamplesPerTile + 1)]);

        private static UnitType[] Types() =>
            new[] { new UnitType(100, 100, 200, 10, (ushort)Locomotion.Leg, true) };

        private static Simulation World(TerrainCosts costs, Heightfield field, int capacity)
        {
            var world = new Simulation(capacity, field.WidthCm, field.HeightCm, 1234, Types(), field);
            world.BindGroupNavigation(Binding(costs));
            return world;
        }

        private static int StepEmpty(Simulation world)
        {
            world.Step(Array.Empty<Command>());
            return 1;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static string Hash(Simulation world) =>
            BitConverter.ToString(world.ComputeStateHash()).Replace("-", "");

        private static string Positions(Simulation world, int count)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                world.TryGetUnit((uint)(i + 1), out UnitSnapshot unit);
                text.Append(unit.X).Append(',').Append(unit.Y).Append(';');
            }
            return text.ToString();
        }

        private static int[] Zeros(int count) => new int[count];

        // Starts 20 members in one region, orders them through the only open
        // seam portal (row 20) and requires arrival, seam discipline and a
        // drained work backlog.
        private static void SeamTraversal(TerrainCosts costs)
        {
            var field = Flat(2, 1);
            var world = World(costs, field, 32);
            var open = Block(99000, 0, 101000, 20000);
            var shut = Block(99000, 21000, 101000, 100000);
            world.Step(Array.Empty<Command>(), new[] { open, shut }, out bool placed);
            Require(placed && world.PublishNavigation(1), "seam obstacles published");
            var spawn = new Command[20];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: i * 1000 + 500);
            world.Step(spawn);
            var order = new Command[20];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(20 + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 20500, 7, (ushort)Locomotion.Leg);
            world.Step(order);
            var crossed = new Dictionary<uint, int>();
            int ticks = 0;
            while (ticks++ < 4000)
            {
                world.Step(Array.Empty<Command>());
                for (int i = 0; i < 20; i++)
                {
                    uint id = (uint)(i + 1);
                    if (crossed.ContainsKey(id) || !world.TryGetUnit(id, out UnitSnapshot unit)) continue;
                    if (unit.X >= 100000)
                    {
                        Require(unit.Y >= 20000 && unit.Y < 21000, "group crossed outside the open seam");
                        crossed.Add(id, unit.Y);
                    }
                }
                // Finished groups release their state, so arrival is the Gone
                // status plus every unit inside the order radius.
                if (world.GetGroupStatus(0, 7) == GroupStatus.Gone) break;
            }
            Require(crossed.Count == 20, "every member crossed the seam");
            for (int i = 0; i < 20; i++)
                Require(world.TryGetUnit((uint)(i + 1), out UnitSnapshot arrived) &&
                    Math.Abs(arrived.X - 150000) <= 200 && Math.Abs(arrived.Y - 20500) <= 200,
                    "massed group arrives and releases its order");
            Require(world.GroupSearchBacklog == 0 && world.GroupCacheBacklog == 0, "group work drained");
            Require(world.GroupCount == 0, "finished groups free their state");

            var second = World(costs, Flat(2, 1), 32);
            second.Step(Array.Empty<Command>(), new[] { open, shut }, out placed);
            Require(placed && second.PublishNavigation(1), "replica publishes the same edit");
            second.Step(spawn);
            second.Step(order);
            for (int i = 0; i < ticks; i++) StepEmpty(second);
            Require(Hash(world) == Hash(second), "group movement is deterministic");
            Require(world.FindFirstDifference(second) == null, "group replicas report no difference");
        }

        private static SurfacePatch Block(int left, int bottom, int right, int top)
        {
            int cols = (right - left) / 500 + 1;
            int rows = (top - bottom) / 500 + 1;
            return new SurfacePatch((uint)(left + bottom + 7), FeatureKind.Obstacle, 0, 0,
                SurfaceFlags.BlocksMovement, left, bottom, right, top, 500, Zeros(cols * rows));
        }

        // Two groups share one narrow seam. Travelling members must never share
        // a cell, proving occupancy reserves across groups.
        private static void CrossGroupOccupancy(TerrainCosts costs)
        {
            var field = Flat(2, 1);
            var world = World(costs, field, 32);
            var open = Block(99000, 0, 101000, 20000);
            var shut = Block(99000, 21000, 101000, 100000);
            world.Step(Array.Empty<Command>(), new[] { open, shut }, out bool placed);
            Require(placed && world.PublishNavigation(1), "shared seam published");
            var spawn = new Command[20];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: (i / 2) * 1000 + 500);
            world.Step(spawn);
            var order = new Command[20];
            for (int i = 0; i < 10; i++)
                order[i] = new Command(0, (uint)(20 + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 20500, 7, (ushort)Locomotion.Leg);
            for (int i = 10; i < 20; i++)
                order[i] = new Command(0, (uint)(20 + i), CommandKind.GroupMove, (uint)(i + 1),
                    151000, 21500, 8, (ushort)Locomotion.Leg);
            world.Step(order);
            int ticks = 0;
            while (ticks++ < 4000)
            {
                world.Step(Array.Empty<Command>());
                var cells = new HashSet<NavigationCell>();
                for (int g = 7; g <= 8; g++)
                    for (int i = 0; i < 20; i++)
                        if (world.TryGetGroupMemberCell(0, g, (uint)(i + 1), out NavigationCell cell))
                            Require(cells.Add(cell), "two travelling members share a cell");
                // Finished groups release their state.
                if (world.GetGroupStatus(0, 7) == GroupStatus.Gone &&
                    world.GetGroupStatus(0, 8) == GroupStatus.Gone) break;
            }
            for (int i = 0; i < 10; i++)
                Require(world.TryGetUnit((uint)(i + 1), out UnitSnapshot first) &&
                    Math.Abs(first.X - 150000) <= 200 && Math.Abs(first.Y - 20500) <= 200,
                    "first group arrives through the shared seam");
            for (int i = 10; i < 20; i++)
                Require(world.TryGetUnit((uint)(i + 1), out UnitSnapshot second) &&
                    Math.Abs(second.X - 151000) <= 200 && Math.Abs(second.Y - 21500) <= 200,
                    "second group arrives through the shared seam");
        }

        // A mid-order edit closes the seam. Members hold while unpublished,
        // then the route goes stale, rebuilds, and holds as unreachable.
        private static void StaleRebuild(TerrainCosts costs)
        {
            var field = Flat(2, 1);
            var world = World(costs, field, 16);
            var spawn = new Command[5];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: 20500);
            world.Step(spawn);
            var order = new Command[5];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(5 + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 20500, 7, (ushort)Locomotion.Leg);
            world.Step(order);
            for (int i = 0; i < 30; i++) StepEmpty(world);
            var wall = Block(99000, 0, 101000, 100000);
            world.Step(Array.Empty<Command>(), new[] { wall }, out bool placed);
            Require(placed && !world.NavigationReady, "seam closure awaits publication");
            string held = Positions(world, 5);
            for (int i = 0; i < 20; i++) StepEmpty(world);
            Require(Positions(world, 5) == held, "members hold while navigation is unpublished");
            Require(world.PublishNavigation(1), "closure published");
            int ticks = 0;
            while (ticks++ < 1500 && world.GetGroupStatus(0, 7) != GroupStatus.Unreachable)
                StepEmpty(world);
            Require(world.GetGroupStatus(0, 7) == GroupStatus.Unreachable, "closed seam rejects the rebuild");
            held = Positions(world, 5);
            for (int i = 0; i < 50; i++) StepEmpty(world);
            Require(Positions(world, 5) == held, "unreachable members hold their ground");
        }

        // Checkpoint mid-search (field build in flight), restore with the same
        // binding, and require identical continuation.
        private static void CheckpointContinuation(TerrainCosts costs)
        {
            var field = Flat(2, 1);
            var world = World(costs, field, 32);
            var open = Block(99000, 0, 101000, 20000);
            var shut = Block(99000, 21000, 101000, 100000);
            world.Step(Array.Empty<Command>(), new[] { open, shut }, out _);
            world.PublishNavigation(1);
            var spawn = new Command[8];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: i * 1000 + 500);
            world.Step(spawn);
            var order = new Command[8];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(8 + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 20500, 7, (ushort)Locomotion.Leg);
            world.Step(order);
            for (int i = 0; i < 50; i++) StepEmpty(world);
            using var bytes = new MemoryStream();
            world.WriteCheckpoint(bytes);
            bytes.Position = 0;
            Simulation restored = Simulation.ReadCheckpoint(bytes, field, Binding(costs));
            Require(Hash(world) == Hash(restored), "group checkpoint restores the same hash");
            Require(world.FindFirstDifference(restored) == null, "restored groups report no difference");
            for (int i = 0; i < 1000; i++)
            {
                StepEmpty(world);
                StepEmpty(restored);
            }
            Require(Hash(world) == Hash(restored), "restored groups continue identically");
            Require(world.FindFirstDifference(restored) == null, "continued groups report no difference");
        }

        // A group ordered across a depressed trench follows the surface down
        // and back up, proving Sim-authority trench traversal.
        private static void TrenchTraversal(TerrainCosts costs)
        {
            var field = Flat(1, 1);
            var world = World(costs, field, 16);
            int cols = (60000 - 40000) / 500 + 1;
            int rows = (55000 - 45000) / 500 + 1;
            var samples = new int[cols * rows];
            for (int r = 1; r + 1 < rows; r++)
                for (int c = 1; c + 1 < cols; c++)
                    samples[r * cols + c] = -200;
            var trench = new SurfacePatch(9, FeatureKind.Trench, 1, 0, SurfaceFlags.None,
                40000, 45000, 60000, 55000, 500, samples);
            world.Step(Array.Empty<Command>(), new[] { trench }, out bool placed);
            Require(placed && world.PublishNavigation(1), "trench published");
            var spawn = new Command[5];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: 10000 + i * 1000, y: 50000);
            world.Step(spawn);
            var order = new Command[5];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(5 + i), CommandKind.GroupMove, (uint)(i + 1),
                    90000, 50000, 7, (ushort)Locomotion.Leg);
            world.Step(order);
            int lowest = 0;
            int ticks = 0;
            while (ticks++ < 4000)
            {
                world.Step(Array.Empty<Command>());
                for (int i = 0; i < 5; i++)
                    if (world.TryGetUnit((uint)(i + 1), out UnitSnapshot unit) && unit.Z < lowest)
                        lowest = unit.Z;
                if (world.GetGroupStatus(0, 7) == GroupStatus.Gone) break;
            }
            Require(lowest < 0, "travelling members followed the trench floor");
            for (int i = 0; i < 5; i++)
                Require(world.TryGetUnit((uint)(i + 1), out UnitSnapshot arrived) &&
                    Math.Abs(arrived.X - 90000) <= 200 && Math.Abs(arrived.Y - 50000) <= 200,
                    "group crossed the trench");
        }
    }
}
