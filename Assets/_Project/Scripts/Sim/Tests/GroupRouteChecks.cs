using System;
using System.Collections.Generic;
using Sim.Core;

namespace Sim.Tests
{
    public static class GroupRouteChecks
    {
        private sealed class Map : IRegionalNavigation, INavigationRegion
        {
            public uint Revision { get; set; }
            public bool IsReady => true;
            public uint RegionRevision(int x, int y) => Revision;
            public bool IsRegionReady(int x, int y) => true;
            public bool Open { get; set; } = true;
            public INavigationRegion Region(int x, int y, ushort profile) => this;
            public ushort EntryCost(int cell) => 1;
            public bool CanCross(int from, int to) => true;
            public bool CanCrossPortal(NavigationPortal portal, ushort profile) =>
                Open && profile == 1 && portal.From.Cell / FlowField.Side == 20;
        }

        public static void Run()
        {
            const int count = 100;
            var map = new Map();
            var cache = new FlowFieldCache(2);
            var from = new NavigationCell(0, 0, 2099);
            var destination = new NavigationCell(1, 0, 2050);
            var portals = new[] {
                new NavigationPortal(new NavigationCell(0, 0, 99), new NavigationCell(1, 0, 0)),
                new NavigationPortal(from, new NavigationCell(1, 0, 2000))
            };
            var route = new GroupRoute(map, cache, new NavigationCell(0, 0, 0), destination, 1, portals);
            Complete(route, cache);
            Require(route.Status == RouteStatus.Ready, "open portal route found");

            var members = new RouteMember[count];
            var occupied = new HashSet<NavigationCell>();
            var random = new Pcg32(1234, 0);
            for (int i = 0; i < count; i++)
            {
                NavigationCell start;
                do { start = new NavigationCell(0, 0, (int)(random.Next() % FlowField.Cells)); }
                while (!occupied.Add(start));
                members[i] = new RouteMember((uint)i + 1, start);
            }

            int remaining = count;
            int crossings = 0;
            int congestion = 0;
            for (int tick = 0; tick < 1000 && remaining > 0; tick++)
            {
                GroupAdvance progress = route.Advance(members);
                Require(progress.Unreachable == 0 && progress.Stale == 0, "valid group step");
                foreach (RouteMember member in members)
                    if (member.Cell.RegionX == 1 && member.Cell.Cell != portals[1].To.Cell)
                        Require(!member.Cell.Equals(portals[0].To), "closed seam was skipped");
                remaining -= progress.Arrived;
                crossings += progress.Crossings;
                congestion += progress.Congested;
            }
            Require(remaining == 0 && crossings == count && congestion > 0, "group queues and traverses the narrow seam");
            foreach (RouteMember member in members)
                Require(member.Arrived && member.Cell.Equals(destination), "group destination");

            map.Open = false;
            map.Revision++;
            cache.Invalidate(map.Revision);
            int staleLeg = 0;
            Require(route.Follow(from, ref staleLeg, out _) == RouteMove.Stale, "old route rejected after edit");
            var blocked = new GroupRoute(map, cache, from, destination, 1, portals);
            Complete(blocked, cache);
            Require(blocked.Status == RouteStatus.Unreachable, "closed seam yields no route");
        }

        private static void Complete(GroupRoute route, FlowFieldCache cache)
        {
            for (int tick = 0; tick < 3000 && route.Status == RouteStatus.Searching; tick++)
            {
                Require(route.Process(3) <= 3, "route search budget");
                Require(cache.Process(17) <= 17, "flow field work budget");
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
