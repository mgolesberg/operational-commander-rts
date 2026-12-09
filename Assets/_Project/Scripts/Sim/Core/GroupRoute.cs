using System;
using System.Collections.Generic;
using System.IO;

namespace Sim.Core
{
    public readonly struct NavigationCell : IEquatable<NavigationCell>, IComparable<NavigationCell>
    {
        public readonly int RegionX, RegionY, Cell;

        public NavigationCell(int regionX, int regionY, int cell)
        {
            if ((uint)cell >= FlowField.Cells) throw new ArgumentOutOfRangeException(nameof(cell));
            RegionX = regionX;
            RegionY = regionY;
            Cell = cell;
        }

        internal bool SameRegion(NavigationCell other) => RegionX == other.RegionX && RegionY == other.RegionY;
        public bool Equals(NavigationCell other) => SameRegion(other) && Cell == other.Cell;
        public override bool Equals(object obj) => obj is NavigationCell other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(RegionX, RegionY, Cell);

        public int CompareTo(NavigationCell other)
        {
            int compare = RegionY.CompareTo(other.RegionY);
            if (compare != 0) return compare;
            compare = RegionX.CompareTo(other.RegionX);
            return compare != 0 ? compare : Cell.CompareTo(other.Cell);
        }
    }

    public readonly struct NavigationPortal
    {
        public readonly NavigationCell From, To;

        public NavigationPortal(NavigationCell from, NavigationCell to)
        {
            long dx = ((long)to.RegionX - from.RegionX) * FlowField.Side
                + to.Cell % FlowField.Side - from.Cell % FlowField.Side;
            long dy = ((long)to.RegionY - from.RegionY) * FlowField.Side
                + to.Cell / FlowField.Side - from.Cell / FlowField.Side;
            if (from.SameRegion(to) || Math.Abs(dx) + Math.Abs(dy) != 1)
                throw new ArgumentException("A portal must connect adjacent cells across a region boundary.");
            From = from;
            To = to;
        }
    }

    // One region-partitioned portal enumeration shared by every route built for
    // the same window, profile and revision. Routes hold only their own search
    // state; the index is immutable after construction. Partitioning preserves
    // the historical From-major expansion order exactly.
    public sealed class PortalIndex
    {
        private readonly Dictionary<(int X, int Y), NavigationPortal[]> byArrival =
            new Dictionary<(int, int), NavigationPortal[]>();

        public readonly int X0, X1, Y0, Y1;
        public readonly int Count;

        public PortalIndex(ReadOnlySpan<NavigationPortal> portals, int x0, int x1, int y0, int y1)
        {
            X0 = x0;
            X1 = x1;
            Y0 = y0;
            Y1 = y1;
            var ordered = portals.ToArray();
            Array.Sort(ordered, ComparePortals);
            Count = ordered.Length;
            var scratch = new Dictionary<(int X, int Y), List<NavigationPortal>>();
            foreach (NavigationPortal portal in ordered)
            {
                var key = (portal.To.RegionX, portal.To.RegionY);
                if (!scratch.TryGetValue(key, out List<NavigationPortal> list))
                {
                    list = new List<NavigationPortal>();
                    scratch.Add(key, list);
                }
                list.Add(portal);
            }
            foreach (var entry in scratch) byArrival.Add(entry.Key, entry.Value.ToArray());
        }

        public bool TryIncoming(int regionX, int regionY, out NavigationPortal[] edges) =>
            byArrival.TryGetValue((regionX, regionY), out edges);

        private static int ComparePortals(NavigationPortal left, NavigationPortal right)
        {
            int compare = left.From.CompareTo(right.From);
            return compare != 0 ? compare : left.To.CompareTo(right.To);
        }
    }

    // An immutable profile/revision view of published navigation topology.
    public interface IRegionalNavigation
    {
        uint Revision { get; }
        bool IsReady { get; }
        uint RegionRevision(int x, int y);
        bool IsRegionReady(int x, int y);
        INavigationRegion Region(int x, int y, ushort profile);
        bool CanCrossPortal(NavigationPortal portal, ushort profile);
    }

    public enum RouteStatus { Searching, Ready, Unreachable, Stale }
    public enum RouteMove { Waiting, Step, CrossPortal, Arrived, Unreachable, Stale }

    public struct RouteMember
    {
        public uint Id { get; }
        public NavigationCell Cell { get; internal set; }
        public bool Arrived { get; internal set; }
        internal int Leg;

        public RouteMember(uint id, NavigationCell cell)
        {
            if (id == 0) throw new ArgumentOutOfRangeException(nameof(id));
            Id = id;
            Cell = cell;
            Arrived = false;
            Leg = 0;
        }
    }

    public readonly struct GroupAdvance
    {
        public readonly int Arrived, Crossings, Congested, Waiting, Unreachable, Stale;

        internal GroupAdvance(int arrived, int crossings, int congested, int waiting, int unreachable, int stale)
        {
            Arrived = arrived;
            Crossings = crossings;
            Congested = congested;
            Waiting = waiting;
            Unreachable = unreachable;
            Stale = stale;
        }
    }

    public sealed class GroupRoute
    {
        private sealed class SearchNode
        {
            public readonly NavigationCell Target;
            public readonly NavigationPortal? Portal;
            public readonly SearchNode Next;
            public uint RegionRevision;

            public SearchNode(NavigationCell target, NavigationPortal? portal = null, SearchNode next = null)
            {
                Target = target;
                Portal = portal;
                Next = next;
            }
        }

        private readonly IRegionalNavigation topology;
        private readonly FlowFieldCache cache;
        private readonly NavigationCell origin;
        private readonly NavigationCell destination;
        private readonly ushort profile;
        private readonly uint revision;
        private uint checkedRevision;
        private readonly PortalIndex portals;
        private readonly Queue<SearchNode> pending = new Queue<SearchNode>();
        private readonly HashSet<NavigationCell> visited = new HashSet<NavigationCell>();
        private readonly List<SearchNode> route = new List<SearchNode>();
        private int portalCursor;
        private readonly HashSet<NavigationCell> occupied = new HashSet<NavigationCell>();

        public RouteStatus Status { get; private set; }
        public int SearchBacklog => pending.Count;

        // The backwards breadth-first search minimizes portal crossings. A portal is
        // eligible only when its arrival cell can reach the next exit in that region.
        public GroupRoute(IRegionalNavigation topology, FlowFieldCache cache, NavigationCell origin,
            NavigationCell destination, ushort profile, ReadOnlySpan<NavigationPortal> portals)
            : this(topology, cache, origin, destination, profile, SharedIndex(portals, origin, destination))
        {
        }

        internal GroupRoute(IRegionalNavigation topology, FlowFieldCache cache, NavigationCell origin,
            NavigationCell destination, ushort profile, PortalIndex portals)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
            this.portals = portals ?? throw new ArgumentNullException(nameof(portals));
            this.origin = origin;
            this.destination = destination;
            this.profile = profile;
            revision = topology.Revision;
            checkedRevision = revision;
            if (!topology.IsReady || (cache.IsRegional ? !cache.Uses(topology) : cache.Revision != revision))
                throw new ArgumentException("Flow cache and topology revisions must match.", nameof(cache));
            pending.Enqueue(new SearchNode(destination));
            visited.Add(destination);
        }

        // Unclamped superset window for ad-hoc routes built without map
        // dimensions. Unknown regions read revision 0, so the superset only
        // risks a redundant rebuild, never a missed one.
        private static PortalIndex SharedIndex(ReadOnlySpan<NavigationPortal> portals,
            NavigationCell origin, NavigationCell destination)
        {
            int x0 = origin.RegionX, x1 = origin.RegionX, y0 = origin.RegionY, y1 = origin.RegionY;
            foreach (NavigationPortal portal in portals)
            {
                x0 = Math.Min(x0, Math.Min(portal.From.RegionX, portal.To.RegionX) - 1);
                x1 = Math.Max(x1, Math.Max(portal.From.RegionX, portal.To.RegionX) + 1);
                y0 = Math.Min(y0, Math.Min(portal.From.RegionY, portal.To.RegionY) - 1);
                y1 = Math.Max(y1, Math.Max(portal.From.RegionY, portal.To.RegionY) + 1);
            }
            return new PortalIndex(portals,
                Math.Min(x0, Math.Min(origin.RegionX, destination.RegionX) - 1),
                Math.Max(x1, Math.Max(origin.RegionX, destination.RegionX) + 1),
                Math.Min(y0, Math.Min(origin.RegionY, destination.RegionY) - 1),
                Math.Max(y1, Math.Max(origin.RegionY, destination.RegionY) + 1));
        }

        // Advances a bounded number of node/edge examinations. The caller gives
        // the shared field cache its own work quota each simulation tick.
        public int Process(int quota)
        {
            if (quota < 0) throw new ArgumentOutOfRangeException(nameof(quota));
            if (Stale)
            {
                Status = RouteStatus.Stale;
                return 0;
            }

            int work = 0;
            while (Status == RouteStatus.Searching && work < quota)
            {
                if (pending.Count == 0)
                {
                    Status = RouteStatus.Unreachable;
                    break;
                }

                SearchNode node = pending.Peek();
                if (!TryField(node.Target, out FlowField field)) break;
                work++;
                if (origin.SameRegion(node.Target) && field.Cost(origin.Cell) != uint.MaxValue)
                {
                    for (SearchNode leg = node; leg != null; leg = leg.Next)
                    {
                        leg.RegionRevision = topology.RegionRevision(leg.Target.RegionX, leg.Target.RegionY);
                        route.Add(leg);
                    }
                    pending.Clear();
                    Status = RouteStatus.Ready;
                    break;
                }

                if (!portals.TryIncoming(node.Target.RegionX, node.Target.RegionY, out var edges)
                    || portalCursor == edges.Length)
                {
                    pending.Dequeue();
                    portalCursor = 0;
                    continue;
                }

                NavigationPortal portal = edges[portalCursor];
                if (!topology.IsRegionReady(portal.From.RegionX, portal.From.RegionY)) break;
                portalCursor++;
                if (field.Cost(portal.To.Cell) != uint.MaxValue &&
                    topology.CanCrossPortal(portal, profile) && visited.Add(portal.From))
                    pending.Enqueue(new SearchNode(portal.From, portal, node));
            }
            return work;
        }

        // First route leg whose target shares the member's region. Shared fields
        // route any cell in the region, so a reset or rebuilt route re-snaps to
        // the member's current region. Routes that revisit a region keep the
        // first visit; wide detours outside the enumerated window stay unreachable.
        internal bool TryLegForRegion(NavigationCell cell, out int leg)
        {
            for (int i = 0; i < route.Count; i++)
                if (cell.SameRegion(route[i].Target))
                {
                    leg = i;
                    return true;
                }
            leg = 0;
            return false;
        }

        public RouteMove Follow(NavigationCell current, ref int legIndex, out NavigationCell next)
        {
            next = current;
            if (Stale) return RouteMove.Stale;
            if (Status == RouteStatus.Searching) return RouteMove.Waiting;
            if (Status != RouteStatus.Ready || (uint)legIndex >= (uint)route.Count)
                return RouteMove.Unreachable;

            SearchNode leg = route[legIndex];
            if (!current.SameRegion(leg.Target)) return RouteMove.Unreachable;
            if (!TryField(leg.Target, out FlowField field)) return RouteMove.Waiting;
            if (current.Equals(leg.Target) && field.Cost(current.Cell) != uint.MaxValue)
            {
                if (!leg.Portal.HasValue) return RouteMove.Arrived;
                NavigationPortal portal = leg.Portal.Value;
                if (!topology.CanCrossPortal(portal, profile)) return RouteMove.Stale;
                next = portal.To;
                legIndex++;
                return RouteMove.CrossPortal;
            }
            if (!field.TryNext(current.Cell, out int cell)) return RouteMove.Unreachable;
            next = new NavigationCell(current.RegionX, current.RegionY, cell);
            return RouteMove.Step;
        }

        // Resolves one cell intent per member in stable unit-ID order. Arrivals
        // leave the travelling formation so other members can reach the goal.
        public GroupAdvance Advance(Span<RouteMember> members)
        {
            occupied.Clear();
            uint previous = 0;
            foreach (ref RouteMember member in members)
            {
                if (member.Id <= previous)
                    throw new ArgumentException("Route members must be ordered by unique positive unit ID.", nameof(members));
                previous = member.Id;
                if (!member.Arrived && !occupied.Add(member.Cell))
                    throw new ArgumentException("Two travelling members start in the same cell.", nameof(members));
            }

            int arrived = 0, crossings = 0, congested = 0, waiting = 0, unreachable = 0, stale = 0;
            foreach (ref RouteMember member in members)
            {
                if (member.Arrived) continue;
                int nextLeg = member.Leg;
                RouteMove move = Follow(member.Cell, ref nextLeg, out NavigationCell next);
                switch (move)
                {
                    case RouteMove.Step:
                    case RouteMove.CrossPortal:
                        if (!occupied.Add(next))
                        {
                            congested++;
                            break;
                        }
                        occupied.Remove(member.Cell);
                        member.Cell = next;
                        member.Leg = nextLeg;
                        if (move == RouteMove.CrossPortal) crossings++;
                        break;
                    case RouteMove.Arrived:
                        occupied.Remove(member.Cell);
                        member.Arrived = true;
                        arrived++;
                        break;
                    case RouteMove.Waiting: waiting++; break;
                    case RouteMove.Unreachable: unreachable++; break;
                    case RouteMove.Stale: stale++; break;
                }
            }
            return new GroupAdvance(arrived, crossings, congested, waiting, unreachable, stale);
        }

        internal void WriteState(BinaryWriter writer)
        {
            writer.Write((byte)Status);
            writer.Write(revision);
            writer.Write(checkedRevision);
            WriteCell(writer, origin);
            WriteCell(writer, destination);
            writer.Write(profile);
            writer.Write(portalCursor);
            var ordered = new List<NavigationCell>(visited);
            ordered.Sort();
            writer.Write(ordered.Count);
            foreach (var cell in ordered) WriteCell(writer, cell);
            writer.Write(route.Count);
            foreach (var leg in route) WriteChainLink(writer, leg);
            var pendingList = new List<SearchNode>(pending);
            writer.Write(pendingList.Count);
            foreach (var node in pendingList) WriteChain(writer, node);
        }

        internal void ReadState(BinaryReader reader)
        {
            var status = (RouteStatus)reader.ReadByte();
            if ((uint)status > (uint)RouteStatus.Stale) throw new InvalidDataException("Invalid route status.");
            if (reader.ReadUInt32() != revision) throw new InvalidDataException("Route revision mismatch.");
            uint savedChecked = reader.ReadUInt32();
            NavigationCell savedOrigin = ReadCell(reader);
            NavigationCell savedDestination = ReadCell(reader);
            if (!savedOrigin.Equals(origin) || !savedDestination.Equals(destination) ||
                reader.ReadUInt16() != profile)
                throw new InvalidDataException("Route endpoints mismatch.");
            int cursor = reader.ReadInt32();
            int visitedCount = reader.ReadInt32();
            if (cursor < 0 || visitedCount < 0) throw new InvalidDataException("Invalid route progress.");
            var restoredVisited = new HashSet<NavigationCell>();
            for (int i = 0; i < visitedCount; i++)
                if (!restoredVisited.Add(ReadCell(reader)))
                    throw new InvalidDataException("Repeated route cell.");
            int legCount = reader.ReadInt32();
            if (legCount < 0) throw new InvalidDataException("Invalid route legs.");
            var restoredRoute = new List<SearchNode>(legCount);
            for (int i = 0; i < legCount; i++) restoredRoute.Add(ReadChainLink(reader));
            int pendingCount = reader.ReadInt32();
            if (pendingCount < 0) throw new InvalidDataException("Invalid route backlog.");
            var restoredPending = new Queue<SearchNode>();
            for (int i = 0; i < pendingCount; i++) restoredPending.Enqueue(ReadChain(reader));
            pending.Clear();
            foreach (var node in restoredPending) pending.Enqueue(node);
            visited.Clear();
            foreach (var cell in restoredVisited) visited.Add(cell);
            route.Clear();
            route.AddRange(restoredRoute);
            portalCursor = cursor;
            checkedRevision = savedChecked;
            Status = status;
        }

        private static void WriteCell(BinaryWriter writer, NavigationCell cell)
        {
            writer.Write(cell.RegionX);
            writer.Write(cell.RegionY);
            writer.Write(cell.Cell);
        }

        private static NavigationCell ReadCell(BinaryReader reader) =>
            new NavigationCell(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

        private static void WritePortal(BinaryWriter writer, NavigationPortal portal)
        {
            WriteCell(writer, portal.From);
            WriteCell(writer, portal.To);
        }

        private static NavigationPortal ReadPortal(BinaryReader reader) =>
            new NavigationPortal(ReadCell(reader), ReadCell(reader));

        private static void WriteChainLink(BinaryWriter writer, SearchNode node)
        {
            WriteCell(writer, node.Target);
            writer.Write(node.Portal.HasValue);
            if (node.Portal.HasValue) WritePortal(writer, node.Portal.Value);
            writer.Write(node.RegionRevision);
        }

        private static SearchNode ReadChainLink(BinaryReader reader)
        {
            var target = ReadCell(reader);
            NavigationPortal? portal = null;
            if (reader.ReadBoolean()) portal = ReadPortal(reader);
            return new SearchNode(target, portal) { RegionRevision = reader.ReadUInt32() };
        }

        private static void WriteChain(BinaryWriter writer, SearchNode node)
        {
            int depth = 0;
            for (var link = node; link != null; link = link.Next) depth++;
            writer.Write(depth);
            for (var link = node; link != null; link = link.Next) WriteChainLink(writer, link);
        }

        private static SearchNode ReadChain(BinaryReader reader)
        {
            int depth = reader.ReadInt32();
            if (depth <= 0) throw new InvalidDataException("Invalid route chain.");
            var links = new List<SearchNode>(depth);
            for (int i = 0; i < depth; i++) links.Add(ReadChainLink(reader));
            SearchNode next = null;
            for (int i = links.Count - 1; i >= 0; i--)
                next = new SearchNode(links[i].Target, links[i].Portal, next)
                {
                    RegionRevision = links[i].RegionRevision
                };
            return next;
        }

        private bool Stale
        {
            get
            {
                if (!topology.IsReady) return true;
                if (!cache.IsRegional) return topology.Revision != revision || cache.Revision != revision;
                // Searching routes keep their progress when an edit lands outside
                // their window: no portal in the window can change crossability.
                if (Status != RouteStatus.Ready) return WindowStale();
                if (checkedRevision == topology.Revision) return false;
                foreach (SearchNode leg in route)
                    if (topology.RegionRevision(leg.Target.RegionX, leg.Target.RegionY) != leg.RegionRevision)
                        return true;
                checkedRevision = topology.Revision;
                return false;
            }
        }

        // Staleness is a pure function of the window region revisions, which only
        // move when the global terrain revision moves, so cache it per route and
        // re-evaluate at most once per revision. Follow checks Stale per member
        // per tick; without this the window scan would run 50,000 times a tick.
        private uint staleCheckedRevision;
        private bool staleCheckedValid;
        private bool staleCached;

        private bool WindowStale()
        {
            uint current = topology.Revision;
            if (staleCheckedValid && staleCheckedRevision == current) return staleCached;
            // No commit since this route was built: no window region could move.
            if (current == revision)
            {
                staleCheckedRevision = current;
                staleCheckedValid = true;
                staleCached = false;
                return false;
            }
            bool stale = false;
            for (int ry = portals.Y0; ry <= portals.Y1 && !stale; ry++)
            for (int rx = portals.X0; rx <= portals.X1 && !stale; rx++)
                if (topology.RegionRevision(rx, ry) > revision) stale = true;
            staleCheckedRevision = current;
            staleCheckedValid = true;
            staleCached = stale;
            return stale;
        }

        private bool TryField(NavigationCell target, out FlowField field)
        {
            var key = new FlowFieldKey(target.RegionX, target.RegionY, target.Cell, profile,
                cache.IsRegional ? topology.RegionRevision(target.RegionX, target.RegionY) : revision);
            if (cache.TryGet(key, out field)) return true;
            cache.Request(key, topology.Region(target.RegionX, target.RegionY, profile));
            return false;
        }
    }
}
