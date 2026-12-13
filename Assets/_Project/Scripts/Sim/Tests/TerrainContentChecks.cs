using System;
using System.Globalization;
using System.IO;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    public static class TerrainContentChecks
    {
        public static void Run(string authoredCsv)
        {
            var speeds = new TerrainCosts(authoredCsv);
            int cases = 0;
            string[] rows = authoredCsv.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < rows.Length; i++)
            {
                string[] row = rows[i].Split(',');
                var ground = (GroundKind)Enum.Parse(typeof(GroundKind), row[0]);
                var vegetation = row[1] == "-" ? Vegetation.Clear : (Vegetation)Enum.Parse(typeof(Vegetation), row[1]);
                var profile = new TerrainProfile(ground, vegetation, row[2] == "Soft", row[3] == "Wet");
                for (int column = 0; column < 5; column++)
                {
                    var locomotion = (Locomotion)column;
                    int expected = (int)(100 * decimal.Parse(row[4 + column], CultureInfo.InvariantCulture));
                    int cost = expected == 0 ? 0 : (int)Math.Ceiling(10000m / expected);
                    if (speeds.SpeedPercent(profile, locomotion) != expected || speeds.EntryCost(profile, locomotion) != cost)
                        throw new InvalidOperationException($"Terrain cost mismatch for authored row {i}, column {column}.");
                    cases++;
                }
            }
            if (cases != 155) throw new InvalidOperationException("Expected all 155 terrain and locomotion combinations.");
            Console.WriteLine("155 authored terrain cost cases passed.");
            CheckTerrainPortal(speeds);
            CheckRegionalReuse(speeds);
            SpeedLaneChecks.Run(speeds, new OCP.TerrainSpeedTable(authoredCsv));
        }

        private static void CheckTerrainPortal(TerrainCosts costs)
        {
            var ground = new Heightfield(2, 1, new short[401 * 201]);
            var simulation = new Simulation(1, 200000, 100000, 1234,
                new[] { new UnitType(80, 100, 180, 10) }, ground);
            var from = new NavigationCell(0, 0, 2099);
            var to = new NavigationCell(1, 0, 2000);
            var portal = new NavigationPortal(from, to);
            var road = new TerrainProfile(GroundKind.Road);
            var water = new TerrainProfile(GroundKind.WaterDeep);
            TerrainProfile BaseProfile(int x, int y) => y < 1000 ? water : road;
            bool Allows(Locomotion profile, NavigationCell start, NavigationCell end) =>
                start.RegionX == end.RegionX || profile == Locomotion.Leg;
            var topology = new TerrainNavigation(simulation, costs, BaseProfile, Allows);
            INavigationRegion tile = topology.Region(0, 0, (ushort)Locomotion.Leg);
            Require(tile.EntryCost(0) == 0 && tile.EntryCost(105) == 100, "authored area costs");
            Require(topology.CanCrossPortal(portal, (ushort)Locomotion.Leg) &&
                !topology.CanCrossPortal(portal, (ushort)Locomotion.Track), "profile-specific portal permission");

            // A thin solid patch tests the segment between centers, including
            // the boundary at the far cell center.
            var barrier = new SurfacePatch(1, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                100000, 20000, 100500, 21000, 500, new int[6]);
            simulation.Step(Array.Empty<Command>(), new[] { barrier }, out bool placed);
            Require(placed && !topology.IsRegionReady(0, 0) && !topology.CanCrossPortal(portal, (ushort)Locomotion.Leg),
                "old topology invalidated at the construction tick");
            Require(simulation.PublishNavigation(1), "current terrain revision published");
            var rebuilt = new TerrainNavigation(simulation, costs, BaseProfile, Allows);
            Require(rebuilt.IsReady && !rebuilt.CanCrossPortal(portal, (ushort)Locomotion.Leg),
                "published portal rejects a segment through the new solid patch");
            Console.WriteLine("Regional group routing and terrain portal checks passed.");
        }

        private static void CheckRegionalReuse(TerrainCosts costs)
        {
            var ground = new Heightfield(3, 1, new short[601 * 201]);
            var world = new Simulation(1, 300000, 100000, 1234,
                new[] { new UnitType(80, 100, 180, 10) }, ground);
            var road = new TerrainProfile(GroundKind.Road);
            var topology = new TerrainNavigation(world, costs, (x, y) => road, (profile, from, to) => true);
            var cache = new FlowFieldCache(4, topology);
            var west = new NavigationCell(0, 0, 20);
            var center = new NavigationCell(1, 0, 20);
            var westExit = new NavigationCell(0, 0, 21);
            var centerExit = new NavigationCell(1, 0, 21);
            var safe = new GroupRoute(topology, cache, west, westExit, 0, Array.Empty<NavigationPortal>());
            var changed = new GroupRoute(topology, cache, center, centerExit, 0, Array.Empty<NavigationPortal>());
            for (int tick = 0; tick < 1000 &&
                (safe.Status == RouteStatus.Searching || changed.Status == RouteStatus.Searching); tick++)
            {
                safe.Process(2);
                changed.Process(2);
                cache.Process(32);
            }
            Require(safe.Status == RouteStatus.Ready && changed.Status == RouteStatus.Ready, "initial routes");
            var westKey = new FlowFieldKey(0, 0, 21, 0, 0);
            var centerKey = new FlowFieldKey(1, 0, 21, 0, 0);
            Require(cache.TryGet(westKey, out FlowField initial), "west field built");
            Require(cache.TryGet(centerKey, out _), "center field built");
            cache.Request(new FlowFieldKey(2, 0, 21, 0, 0), topology.Region(2, 0, 0));
            cache.Process(1);
            var barrier = new SurfacePatch(2, FeatureKind.Obstacle, 0, 0, SurfaceFlags.BlocksMovement,
                199500, 1000, 200500, 2000, 500, new int[9]);
            world.Step(Array.Empty<Command>(), new[] { barrier }, out bool placed);
            Require(placed && world.IsNavigationRegionReady(0, 0) && !world.IsNavigationRegionReady(1, 0) &&
                !world.IsNavigationRegionReady(2, 0), "affected seam invalidates both regions");
            int safeLeg = 0, changedLeg = 0;
            Require(cache.TryGet(westKey, out FlowField reused) && ReferenceEquals(initial, reused) &&
                safe.Follow(west, ref safeLeg, out NavigationCell next) == RouteMove.Step && next.Equals(westExit),
                "unaffected route and field are usable before publication");
            Require(!cache.TryGet(centerKey, out _) &&
                changed.Follow(center, ref changedLeg, out _) == RouteMove.Stale, "affected field and route rejected");
            Require(cache.Process(1) == 1 && cache.Backlog == 0, "in-progress affected field discarded");

            using var checkpoint = new MemoryStream();
            world.WriteCheckpoint(checkpoint);
            checkpoint.Position = 0;
            Simulation restored = Simulation.ReadCheckpoint(checkpoint, ground);
            Require(restored.IsNavigationRegionReady(0, 0) && !restored.IsNavigationRegionReady(1, 0) &&
                restored.NavigationRegionRevision(2, 0) == world.NavigationRegionRevision(2, 0),
                "regional state is derived identically on checkpoint restore");
            Require(!world.PublishNavigation(0) && world.PublishNavigation(1) && world.IsNavigationRegionReady(1, 0),
                "only the current revision restores the edited region");
            var nextKey = new FlowFieldKey(1, 0, 21, 0, 1);
            Require(cache.Request(nextKey, topology.Region(1, 0, 0)), "rebuilt region accepts current field");
            cache.Process(10001);
            Require(cache.TryGet(nextKey, out _) && cache.TryGet(westKey, out _),
                "updated and retained fields coexist");
            Console.WriteLine("Selective regional publication and route reuse checks passed.");
        }

        private static void Require(bool pass, string message)
        {
            if (!pass) throw new InvalidOperationException(message);
        }
    }
}
