using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        // Adapt authored paint and constructed surfaces to Sim's regional fields.
        // Routes are derived entirely from current cells and terrain, so a restored
        // world can start with an empty cache without changing steering.
        private sealed class GameplayNavigation : IRegionalNavigation
        {
            private readonly ITerrainQueries map;
            private readonly FlowFieldCache fields;
            private readonly Dictionary<(int, int), RegionView> regions = new Dictionary<(int, int), RegionView>();
            private readonly Dictionary<(NavigationCell, NavigationCell), GroupRoute> routes =
                new Dictionary<(NavigationCell, NavigationCell), GroupRoute>();
            private PortalIndex portals;

            public GameplayNavigation(ITerrainQueries map)
            {
                this.map = map;
                fields = new FlowFieldCache(topology: this);
            }

            public uint Revision { get; private set; }
            public bool IsReady => true;
            public bool IsRegionReady(int x, int y) => true;
            public uint RegionRevision(int x, int y) => Revision;

            public void Invalidate()
            {
                Revision++;
                routes.Clear();
                regions.Clear();
                portals = null;
            }

            public INavigationRegion Region(int x, int y, ushort profile)
            {
                if (!regions.TryGetValue((x, y), out var region))
                    regions.Add((x, y), region = new RegionView(this, x, y));
                return region;
            }

            private void Center(NavigationCell cell, out int x, out int y)
            {
                CellCenter(cell, out x, out y);
                x = Math.Min(x, map.Width * 100 - 1);
                y = Math.Min(y, map.Height * 100 - 1);
            }

            private bool Cross(NavigationCell from, NavigationCell to)
            {
                Center(from, out int x, out int y);
                Center(to, out int tx, out int ty);
                return map.CanTraverse(x / 100f, y / 100f, tx / 100f, ty / 100f);
            }

            public bool CanCrossPortal(NavigationPortal portal, ushort profile) =>
                Region(portal.From.RegionX, portal.From.RegionY, profile).EntryCost(portal.From.Cell) != 0 &&
                Region(portal.To.RegionX, portal.To.RegionY, profile).EntryCost(portal.To.Cell) != 0 &&
                Cross(portal.From, portal.To);

            private sealed class RegionView : INavigationRegion
            {
                private readonly GameplayNavigation nav;
                private readonly int x, y;
                public RegionView(GameplayNavigation nav, int x, int y)
                {
                    this.nav = nav;
                    this.x = x;
                    this.y = y;
                }

                public ushort EntryCost(int cell)
                {
                    var key = new NavigationCell(x, y, cell);
                    CellCenter(key, out int cx, out int cy);
                    if (cx - FlowField.CellCm / 2 >= nav.map.Width * 100 ||
                        cy - FlowField.CellCm / 2 >= nav.map.Height * 100) return 0;
                    nav.Center(key, out cx, out cy);
                    if (!nav.map.IsPassable(cx / 100, cy / 100)) return 0;
                    return (ushort)Math.Clamp(nav.map.MoveCostAt(cx / 100, cy / 100) * 100f, 1f, ushort.MaxValue);
                }

                public bool CanCross(int from, int to) =>
                    nav.Cross(new NavigationCell(x, y, from), new NavigationCell(x, y, to));
            }

            private PortalIndex Portals()
            {
                if (portals != null) return portals;
                int maxX = (map.Width * 100 - 1) / Heightfield.TileCm;
                int maxY = (map.Height * 100 - 1) / Heightfield.TileCm;
                var edges = new List<NavigationPortal>();
                for (int y = 0; y <= maxY; y++)
                for (int x = 0; x <= maxX; x++)
                {
                    if (x < maxX) AddEdgePortals(this, edges, x, y, x + 1, y, 0);
                    if (y < maxY) AddEdgePortals(this, edges, x, y, x, y + 1, 0);
                }
                return portals = new PortalIndex(edges.ToArray(), 0, maxX, 0, maxY);
            }

            // A local field is shared by all origins. Only search portals if a
            // regional boundary must be crossed to reach the destination.
            private bool LocalStep(NavigationCell start, NavigationCell goal, out NavigationCell next)
            {
                var key = new FlowFieldKey(goal.RegionX, goal.RegionY, goal.Cell, 0, Revision);
                if (!fields.TryGet(key, out var field))
                {
                    fields.Request(key, Region(goal.RegionX, goal.RegionY, 0));
                    fields.Process(FlowField.Cells + 1);
                    if (!fields.TryGet(key, out field))
                        throw new InvalidOperationException("Gameplay field did not finish within one regional build.");
                }
                bool reachable = field.TryNext(start.Cell, out int cell);
                next = new NavigationCell(start.RegionX, start.RegionY, cell);
                return reachable;
            }

            public bool Waypoint(int x, int y, ref int tx, ref int ty)
            {
                if (map.CanTraverse(x / 100f, y / 100f, tx / 100f, ty / 100f)) return true;
                var start = CellOf(x, y);
                var goal = CellOf(tx, ty);
                if (start.Equals(goal)) return false;
                NavigationCell next;
                if ((!start.SameRegion(goal) || !LocalStep(start, goal, out next)) &&
                    !PortalStep(start, goal, out next)) return false;
                Center(next, out tx, out ty);
                if (!map.CanTraverse(x / 100f, y / 100f, tx / 100f, ty / 100f))
                    Center(start, out tx, out ty);
                return tx != x || ty != y;
            }

            private bool PortalStep(NavigationCell start, NavigationCell goal, out NavigationCell next)
            {
                next = start;
                if (Portals().Count == 0) return false;
                if (!routes.TryGetValue((start, goal), out var route))
                {
                    if (routes.Count >= 1024) routes.Clear();
                    route = new GroupRoute(this, fields, start, goal, 0, Portals());
                    routes.Add((start, goal), route);
                    while (route.Status == RouteStatus.Searching)
                    {
                        route.Process(FlowField.Cells);
                        fields.Process(FlowField.Cells + 1);
                    }
                }
                int leg = 0;
                var move = route.Follow(start, ref leg, out next);
                if (move == RouteMove.Waiting)
                {
                    fields.Process(FlowField.Cells + 1);
                    move = route.Follow(start, ref leg, out next);
                }
                return move == RouteMove.Step || move == RouteMove.CrossPortal;
            }
        }
    }
}
