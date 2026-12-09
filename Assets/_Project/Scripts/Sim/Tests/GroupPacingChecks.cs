using System;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    // Pacing remediations for F-017/F-021: shared portal enumeration, staggered
    // rebuilds on a deterministic schedule, and a raised field-build quota that
    // does not change field contents. All cases run on seed 1234.
    public static class GroupPacingChecks
    {
        private static readonly int[] Speeds = { 20000, 20000, 20000, 20000, 20000 };

        public static void Run(string csv)
        {
            var costs = new TerrainCosts(csv);
            FieldQuotaEquivalence();
            PortalSharing(costs);
            UnaffectedGroupsKeepSearching(costs);
            StaggeredRebuilds(costs);
            Console.WriteLine("Group pacing, portal sharing and rebuild schedule passed.");
        }

        private sealed class OpenRegion : INavigationRegion
        {
            public ushort EntryCost(int cell) => 1;
            public bool CanCross(int from, int to) => true;
        }

        // Draining the same field request with quota 1 or with a large quota
        // must publish identical integration costs and directions.
        private static void FieldQuotaEquivalence()
        {
            var key = new FlowFieldKey(0, 0, 0, 0, 0);
            var slow = new FlowFieldCache(4);
            var fast = new FlowFieldCache(4);
            Require(slow.Request(key, new OpenRegion()), "slow field requested");
            Require(fast.Request(key, new OpenRegion()), "fast field requested");
            FlowField slowField = null;
            for (int i = 0; i < 60000 && slowField == null; i++)
            {
                Require(slow.Process(1) <= 1, "slow field work budget");
                slow.TryGet(key, out slowField);
            }
            Require(slowField != null, "slow field completed");
            FlowField fastField = null;
            for (int i = 0; i < 10 && fastField == null; i++)
            {
                Require(fast.Process(100000) <= 100000, "fast field work budget");
                fast.TryGet(key, out fastField);
            }
            Require(fastField != null, "fast field completed");
            for (int cell = 0; cell < FlowField.Cells; cell++)
            {
                Require(slowField.Cost(cell) == fastField.Cost(cell), "field cost pacing invariance");
                bool slowOk = slowField.TryNext(cell, out int slowNext);
                bool fastOk = fastField.TryNext(cell, out int fastNext);
                Require(slowOk == fastOk && slowNext == fastNext, "field direction pacing invariance");
            }
        }

        private static Heightfield Flat(int tilesX, int tilesY) =>
            new Heightfield(tilesX, tilesY, new short[checked(tilesX * Heightfield.SamplesPerTile + 1) *
                checked(tilesY * Heightfield.SamplesPerTile + 1)]);

        private static UnitType[] Types() =>
            new[] { new UnitType(100, 100, 200, 10, (ushort)Locomotion.Leg, true) };

        private static GroupNavigationBinding Binding(TerrainCosts costs) =>
            new GroupNavigationBinding(costs, (x, y) => new TerrainProfile(GroundKind.Even),
                (loco, from, to) => true, Speeds);

        private static Simulation World(TerrainCosts costs, Heightfield field, int capacity)
        {
            var world = new Simulation(capacity, field.WidthCm, field.HeightCm, 1234, Types(), field);
            world.BindGroupNavigation(Binding(costs));
            return world;
        }

        private static SurfacePatch Wall(uint id) =>
            new SurfacePatch(id, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                99000, 0, 101000, 100000, 500, new int[5 * 201]);

        // Forty groups sharing one origin region and destination share a single
        // portal enumeration; a terrain edit clears the cache for the new revision.
        private static void PortalSharing(TerrainCosts costs)
        {
            var world = World(costs, Flat(2, 1), 64);
            var spawn = new Command[1];
            spawn[0] = new Command(0, 0, CommandKind.Spawn, x: 500, y: 500);
            world.Step(spawn);
            var first = new NavigationCell(0, 0, 0);
            var dest = new NavigationCell(1, 0, 0);
            PortalIndex one = world.GetSharedPortalIndex(first, dest, (ushort)Locomotion.Leg);
            PortalIndex two = world.GetSharedPortalIndex(first, dest, (ushort)Locomotion.Leg);
            Require(ReferenceEquals(one, two), "shared window returns one index");
            Require(world.PortalCacheSize == 1, "one cached window");
            world.Step(Array.Empty<Command>(), new[] { Wall(9182) }, out bool placed);
            Require(placed, "sharing wall placed");
            PortalIndex three = world.GetSharedPortalIndex(first, dest, (ushort)Locomotion.Leg);
            Require(!ReferenceEquals(one, three), "revision change clears the cache");
            Require(world.PortalCacheSize == 1, "one cached window after the edit");
        }

        private static Simulation ScheduleToRebuild(TerrainCosts costs, bool assertSchedule)
        {
            const int groups = 40;
            var world = World(costs, Flat(2, 1), 64);
            var spawn = new Command[groups];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: 500);
            world.Step(spawn);
            var order = new Command[groups];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(groups + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 50000, i + 1, (ushort)Locomotion.Leg);
            world.Step(order);
            if (assertSchedule) Require(world.PortalCacheSize == 1, "formation shares one window");
            for (int i = 0; i < 5; i++) world.Step(Array.Empty<Command>());
            world.Step(Array.Empty<Command>(), new[] { Wall(9183) }, out bool placed);
            Require(placed, "rebuild wall placed");
            int stale = 0;
            for (int g = 1; g <= groups; g++)
                if (world.GetGroupStatus(0, g) == GroupStatus.Stale) stale++;
            if (assertSchedule) Require(stale == groups, "every searching group goes stale on edit");
            world.Step(Array.Empty<Command>());
            int staleAfterOne = 0;
            for (int g = 1; g <= groups; g++)
                if (world.GetGroupStatus(0, g) == GroupStatus.Stale) staleAfterOne++;
            if (assertSchedule) Require(staleAfterOne == groups - 32, "rebuilds stagger at the 32-per-tick quota");
            world.Step(Array.Empty<Command>());
            int staleAfterTwo = 0;
            int searching = 0;
            for (int g = 1; g <= groups; g++)
            {
                GroupStatus status = world.GetGroupStatus(0, g);
                if (status == GroupStatus.Stale) staleAfterTwo++;
                if (status == GroupStatus.Searching) searching++;
            }
            if (assertSchedule) Require(staleAfterTwo == 0 && searching == groups, "deferred groups rebuild next tick");
            for (int i = 0; i < 20; i++) world.Step(Array.Empty<Command>());
            return world;
        }

        // An edit outside every group window rebuilds nothing: searching groups
        // keep their progress instead of restarting on a distant revision bump.
        private static void UnaffectedGroupsKeepSearching(TerrainCosts costs)
        {
            var world = World(costs, Flat(4, 1), 64);
            var spawn = new Command[8];
            for (int i = 0; i < spawn.Length; i++)
                spawn[i] = new Command(0, (uint)i, CommandKind.Spawn, x: i * 1000 + 500, y: 500);
            world.Step(spawn);
            var order = new Command[8];
            for (int i = 0; i < order.Length; i++)
                order[i] = new Command(0, (uint)(8 + i), CommandKind.GroupMove, (uint)(i + 1),
                    150000, 50000, i + 1, (ushort)Locomotion.Leg);
            world.Step(order);
            for (int i = 0; i < 5; i++) world.Step(Array.Empty<Command>());
            var far = new SurfacePatch(9184, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                310000, 0, 311000, 100000, 500, new int[3 * 201]);
            world.Step(Array.Empty<Command>(), new[] { far }, out bool placed);
            Require(placed, "distant wall placed");
            for (int i = 0; i < 5; i++) world.Step(Array.Empty<Command>());
            for (int g = 1; g <= 8; g++)
                Require(world.GetGroupStatus(0, g) == GroupStatus.Searching, "distant edit spares the search");
        }

        // Staggered rebuilds follow stable group order and stay deterministic:
        // two identical edit schedules hash equally.
        private static void StaggeredRebuilds(TerrainCosts costs)
        {
            ScheduleToRebuild(costs, true);
            Simulation first = ScheduleToRebuild(costs, false);
            Simulation second = ScheduleToRebuild(costs, false);
            string a = BitConverter.ToString(first.ComputeStateHash()).Replace("-", "");
            string b = BitConverter.ToString(second.ComputeStateHash()).Replace("-", "");
            Require(a == b, "staggered rebuilds are deterministic");
            Require(first.FindFirstDifference(second) == null, "staggered replicas report no difference");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
