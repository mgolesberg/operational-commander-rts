using System;
using System.Collections.Generic;
using System.IO;
using Sim.Content;
using Sim.Protocol;

namespace Sim.Core
{
    public enum GroupStatus : byte { Searching, Ready, Unreachable, Stale, Gone }

    // Caller-provided navigation content. Speeds are millimeters per second per
    // locomotion profile; portal and transition rules come from the delegates,
    // matching the existing map-caller ownership (F-017 remaining).
    public sealed class GroupNavigationBinding
    {
        public readonly TerrainCosts Costs;
        public readonly Func<int, int, TerrainProfile> BaseProfile;
        public readonly Func<Locomotion, NavigationCell, NavigationCell, bool> AllowsTransition;
        public readonly int[] SpeedsMmPerSec;
        private readonly int[] directSpeedsByUnitType;

        public GroupNavigationBinding(TerrainCosts costs, Func<int, int, TerrainProfile> baseProfile,
            Func<Locomotion, NavigationCell, NavigationCell, bool> allowsTransition, int[] speedsMmPerSec,
            int[] directSpeedsByUnitType = null)
        {
            if (costs == null) throw new ArgumentNullException(nameof(costs));
            if (baseProfile == null) throw new ArgumentNullException(nameof(baseProfile));
            if (allowsTransition == null) throw new ArgumentNullException(nameof(allowsTransition));
            if (speedsMmPerSec == null || speedsMmPerSec.Length != TerrainCosts.LocomotionCount)
                throw new ArgumentException("One positive speed per locomotion profile is required.", nameof(speedsMmPerSec));
            foreach (int speed in speedsMmPerSec)
                if (speed <= 0) throw new ArgumentException("Group speeds must be positive.", nameof(speedsMmPerSec));
            Costs = costs;
            BaseProfile = baseProfile;
            AllowsTransition = allowsTransition;
            SpeedsMmPerSec = (int[])speedsMmPerSec.Clone();
            if (directSpeedsByUnitType != null)
            {
                foreach (int speed in directSpeedsByUnitType)
                    if (speed <= 0) throw new ArgumentException("Direct move speeds must be positive.");
                this.directSpeedsByUnitType = (int[])directSpeedsByUnitType.Clone();
            }
        }

        internal int DirectSpeed(ushort unitType, ushort profile) =>
            directSpeedsByUnitType != null && unitType < directSpeedsByUnitType.Length
                ? directSpeedsByUnitType[unitType] : SpeedsMmPerSec[profile];
    }

    internal sealed class GroupMemberState
    {
        public int Leg;
        public NavigationCell Cell;
        public bool Arrived;
    }

    internal struct DirectLeg
    {
        public int X, Y;
        public ushort Profile;
    }

    internal sealed class DirectOrder
    {
        public int X, Y;
        public ushort Profile;
        public readonly Queue<DirectLeg> Legs = new Queue<DirectLeg>();
    }

    internal sealed class GroupState
    {
        public readonly byte Player;
        public readonly int GroupId;
        public readonly ushort Profile;
        public readonly NavigationCell Origin;
        public readonly NavigationCell Destination;
        public readonly int DestX, DestY;
        public readonly SortedDictionary<uint, GroupMemberState> Members =
            new SortedDictionary<uint, GroupMemberState>();
        public GroupRoute Route;
        public bool NeedsRebuild;

        public GroupState(byte player, int groupId, ushort profile, NavigationCell origin,
            NavigationCell destination, int destX, int destY)
        {
            Player = player;
            GroupId = groupId;
            Profile = profile;
            Origin = origin;
            Destination = destination;
            DestX = destX;
            DestY = destY;
        }
    }

    internal readonly struct PortalWindowKey : IEquatable<PortalWindowKey>
    {
        public readonly int X0, X1, Y0, Y1;
        public readonly ushort Profile;
        public readonly uint TerrainRevision, NavigationRevision;

        public PortalWindowKey(int x0, int x1, int y0, int y1, ushort profile,
            uint terrainRevision, uint navigationRevision)
        {
            X0 = x0;
            X1 = x1;
            Y0 = y0;
            Y1 = y1;
            Profile = profile;
            TerrainRevision = terrainRevision;
            NavigationRevision = navigationRevision;
        }

        public bool Equals(PortalWindowKey other) => X0 == other.X0 && X1 == other.X1 &&
            Y0 == other.Y0 && Y1 == other.Y1 && Profile == other.Profile &&
            TerrainRevision == other.TerrainRevision && NavigationRevision == other.NavigationRevision;
        public override bool Equals(object obj) => obj is PortalWindowKey other && Equals(other);
        public override int GetHashCode() =>
            HashCode.Combine(X0, X1, Y0, Y1, Profile, TerrainRevision, NavigationRevision);
    }

    public sealed partial class Simulation
    {
        private const int GroupSectionMagic = 0x47524F55;
        private const int GroupSearchQuota = 3;
        private const int GroupFieldQuota = 128;
        private const int GroupRebuildQuota = 32;
        private const int GroupArrivalRadiusCm = 200;

        private GroupNavigationBinding groupBinding;
        private TerrainNavigation groupTopology;
        private FlowFieldCache groupCache;
        // One portal enumeration per (window, profile, revision), shared by all
        // groups. The index is immutable after construction; routes hold only
        // their own search state. Entries are keyed by both the terrain and
        // the published navigation revision: an unpublished edit and its
        // publication enumerate different portal sets.
        private readonly Dictionary<PortalWindowKey, PortalIndex> portalCache =
            new Dictionary<PortalWindowKey, PortalIndex>();
        private uint portalCacheTerrainRevision;
        private uint portalCacheNavigationRevision;
        private bool portalCacheValid;
        private readonly SortedDictionary<long, GroupState> groups = new SortedDictionary<long, GroupState>();
        private readonly Dictionary<uint, long> memberGroup = new Dictionary<uint, long>();
        // Single-unit direct orders. Keyed by unit ID in a sorted map so the
        // per-tick steer order is deterministic. Checkpointed in their own
        // trailing section, written only when non-empty so worlds without
        // direct orders keep byte-identical checkpoints.
        private readonly SortedDictionary<uint, DirectOrder> directMoves =
            new SortedDictionary<uint, DirectOrder>();
        // Tick-start position cells of travelling members, frozen for the tick.
        private readonly HashSet<NavigationCell> occupiedCells = new HashSet<NavigationCell>();
        // Cells already claimed this tick. Together with the frozen set this
        // keeps a one-cell gap: a claim needs the cell free of positions and
        // of other claims, so travelling members never share a position cell.
        private readonly HashSet<NavigationCell> claimedCells = new HashSet<NavigationCell>();
        private readonly List<long> groupScratch = new List<long>();

        public int GroupCount => groups.Count;
        public bool HasGroupNavigation => groupBinding != null;

        public void BindGroupNavigation(GroupNavigationBinding binding)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (!HasTerrain) throw new InvalidOperationException("Group navigation requires terrain.");
            groupBinding = binding;
            groupTopology = new TerrainNavigation(this, binding.Costs, binding.BaseProfile, binding.AllowsTransition);
            groupCache = new FlowFieldCache(64, groupTopology);
            portalCache.Clear();
            portalCacheValid = false;
        }

        public GroupStatus GetGroupStatus(byte player, int groupId)
        {
            if (!groups.TryGetValue(GroupKey(player, groupId), out GroupState group)) return GroupStatus.Gone;
            if (group.NeedsRebuild) return GroupStatus.Stale;
            switch (group.Route.Status)
            {
                case RouteStatus.Ready: return GroupStatus.Ready;
                case RouteStatus.Unreachable: return GroupStatus.Unreachable;
                default: return GroupStatus.Searching;
            }
        }

        public bool TryGetGroupMemberCell(byte player, int groupId, uint unitId, out NavigationCell cell)
        {
            cell = default;
            if (!groups.TryGetValue(GroupKey(player, groupId), out GroupState group)) return false;
            if (!group.Members.TryGetValue(unitId, out GroupMemberState member)) return false;
            if (member.Arrived || !slots.TryGetValue(unitId, out int slot)) return false;
            cell = CellOf(x[slot], y[slot]);
            return true;
        }

        public void GetGroupCounts(byte player, int groupId, out int travelling, out int arrived)
        {
            travelling = 0;
            arrived = 0;
            if (!groups.TryGetValue(GroupKey(player, groupId), out GroupState group)) return;
            foreach (var member in group.Members.Values)
            {
                if (member.Arrived) arrived++;
                else travelling++;
            }
        }

        public int GroupSearchBacklog
        {
            get
            {
                int total = 0;
                foreach (var group in groups.Values) total += group.Route.SearchBacklog;
                return total;
            }
        }

        public int GroupCacheBacklog => groupCache == null ? 0 : groupCache.Backlog;

        private static long GroupKey(byte player, int groupId) => ((long)player << 32) | (uint)groupId;

        private static NavigationCell CellOf(int x, int y)
        {
            int regionX = x / Heightfield.TileCm;
            int regionY = y / Heightfield.TileCm;
            int localX = (x - regionX * Heightfield.TileCm) / FlowField.CellCm;
            int localY = (y - regionY * Heightfield.TileCm) / FlowField.CellCm;
            return new NavigationCell(regionX, regionY, localY * FlowField.Side + localX);
        }

        private static void CellCenter(NavigationCell cell, out int x, out int y)
        {
            x = cell.RegionX * Heightfield.TileCm + cell.Cell % FlowField.Side * FlowField.CellCm + FlowField.CellCm / 2;
            y = cell.RegionY * Heightfield.TileCm + cell.Cell / FlowField.Side * FlowField.CellCm + FlowField.CellCm / 2;
        }

        private CommandResult ApplyGroupMove(Command command)
        {
            if (groupBinding == null || !HasTerrain) return CommandResult.Invalid;
            if (command.Type >= TerrainCosts.LocomotionCount || command.Z <= 0 ||
                (uint)command.X >= (uint)WidthCm || (uint)command.Y >= (uint)HeightCm)
                return CommandResult.Invalid;
            if (!slots.TryGetValue(command.Unit, out int slot)) return CommandResult.UnknownUnit;
            if (team[slot] != command.Player) return CommandResult.WrongPlayer;
            var memberCell = CellOf(x[slot], y[slot]);
            long key = GroupKey(command.Player, command.Z);
            if (!groups.TryGetValue(key, out GroupState group))
            {
                var origin = new NavigationCell(memberCell.RegionX, memberCell.RegionY, memberCell.Cell);
                var destination = CellOf(command.X, command.Y);
                group = new GroupState(command.Player, command.Z, command.Type, origin, destination,
                    command.X, command.Y);
                group.Route = new GroupRoute(groupTopology, groupCache, origin, destination, command.Type,
                    GetSharedPortalIndex(origin, destination, command.Type));
                groups.Add(key, group);
            }
            else
            {
                if (group.Profile != command.Type || group.DestX != command.X || group.DestY != command.Y)
                    return CommandResult.Invalid;
                if (memberCell.RegionX != group.Origin.RegionX || memberCell.RegionY != group.Origin.RegionY)
                    return CommandResult.Invalid;
            }
            if (memberGroup.TryGetValue(command.Unit, out long previous) && previous != key)
                LeaveGroup(command.Unit, previous);
            if (!group.Members.TryGetValue(command.Unit, out GroupMemberState member))
            {
                member = new GroupMemberState { Cell = memberCell };
                group.Members.Add(command.Unit, member);
                memberGroup[command.Unit] = key;
            }
            // A group order supersedes a direct order on the same unit.
            directMoves.Remove(command.Unit);
            tacticalOrders.Remove(command.Unit);
            mixedOrderQueues.Remove(command.Unit);
            return CommandResult.Accepted;
        }

        // Single-unit direct move: the Phase 2 order primitive. Same speed
        // rule and arrival radius as group steering, but no portal search, no
        // field build, and no claim-waiting: the unit steers straight at the
        // destination every tick. Blocked ground stops it via the same
        // CanTraverse gate that holds group members. A new DirectMove
        // replaces the order and drops any queued legs; cancel everything
        // with Stop.
        private CommandResult ApplyDirectMove(Command command)
        {
            if (groupBinding == null || !HasTerrain) return CommandResult.Invalid;
            if (command.Type >= TerrainCosts.LocomotionCount ||
                (uint)command.X >= (uint)WidthCm || (uint)command.Y >= (uint)HeightCm)
                return CommandResult.Invalid;
            if (!slots.TryGetValue(command.Unit, out int slot)) return CommandResult.UnknownUnit;
            if (team[slot] != command.Player) return CommandResult.WrongPlayer;
            RemoveFromGroups(command.Unit);
            tacticalOrders.Remove(command.Unit);
            mixedOrderQueues.Remove(command.Unit);
            directMoves[command.Unit] = new DirectOrder { X = command.X, Y = command.Y, Profile = command.Type };
            return CommandResult.Accepted;
        }

        // Queued direct leg: appends behind the live order, or drives
        // immediately when the unit holds no direct order (the same
        // from-Idle rule as the book's shift-queue). Arrival pops the next
        // leg without stopping; the queue drains in order.
        private CommandResult ApplyQueueDirectMove(Command command)
        {
            if (groupBinding == null || !HasTerrain) return CommandResult.Invalid;
            if (command.Type >= TerrainCosts.LocomotionCount ||
                (uint)command.X >= (uint)WidthCm || (uint)command.Y >= (uint)HeightCm)
                return CommandResult.Invalid;
            if (!slots.TryGetValue(command.Unit, out int slot)) return CommandResult.UnknownUnit;
            if (team[slot] != command.Player) return CommandResult.WrongPlayer;
            if (TryAppendMixedOrder(command)) return CommandResult.Accepted;
            RemoveFromGroups(command.Unit);
            tacticalOrders.Remove(command.Unit);
            if (!directMoves.TryGetValue(command.Unit, out DirectOrder order))
            {
                order = new DirectOrder { X = command.X, Y = command.Y, Profile = command.Type };
                directMoves.Add(command.Unit, order);
                return CommandResult.Accepted;
            }
            DirectLeg leg;
            leg.X = command.X;
            leg.Y = command.Y;
            leg.Profile = command.Type;
            order.Legs.Enqueue(leg);
            return CommandResult.Accepted;
        }

        public int DirectMoveCount => directMoves.Count;

        public int RemainingDirectLegs(uint unit) =>
            directMoves.TryGetValue(unit, out DirectOrder order) ? 1 + order.Legs.Count : 0;

        public int DirectQueueCount
        {
            get
            {
                int total = 0;
                foreach (var order in directMoves.Values) total += order.Legs.Count;
                return total;
            }
        }

        // Diagnostics and test surface: the destination of a live direct order.
        public bool TryGetDirectTarget(uint unit, out int x, out int y)
        {
            if (directMoves.TryGetValue(unit, out DirectOrder order))
            {
                x = order.X;
                y = order.Y;
                return true;
            }
            x = 0;
            y = 0;
            return false;
        }

        private void SteerDirectMoves()
        {
            if (groupBinding == null || directMoves.Count == 0) return;
            groupScratch.Clear();
            foreach (var entry in directMoves)
            {
                uint unit = entry.Key;
                if (!slots.TryGetValue(unit, out int slot)) { groupScratch.Add(unit); continue; }
                DirectOrder order = entry.Value;
                long dx = (long)order.X - x[slot];
                long dy = (long)order.Y - y[slot];
                if (dx * dx + dy * dy <= (long)GroupArrivalRadiusCm * GroupArrivalRadiusCm)
                {
                    if (order.Legs.Count == 0)
                    {
                        groupScratch.Add(unit);
                        vx[slot] = 0;
                        vy[slot] = 0;
                        continue;
                    }
                    DirectLeg next = order.Legs.Dequeue();
                    order.X = next.X;
                    order.Y = next.Y;
                    order.Profile = next.Profile;
                }
                SteerToward(slot, order.X, order.Y,
                    ScaledSpeed(slot, order.Profile, groupBinding.DirectSpeed(type[slot], order.Profile)));
            }
            foreach (long key in groupScratch)
            {
                uint unit = (uint)key;
                directMoves.Remove(unit);
                StartNextMixedOrder(unit);
            }
        }

        private void LeaveGroup(uint unitId, long key)
        {
            memberGroup.Remove(unitId);
            if (groups.TryGetValue(key, out GroupState group))
            {
                group.Members.Remove(unitId);
                if (group.Members.Count == 0) groups.Remove(key);
            }
        }

        private void RemoveFromGroups(uint unitId)
        {
            if (memberGroup.TryGetValue(unitId, out long key)) LeaveGroup(unitId, key);
        }

        private void ComputePortalWindow(NavigationCell a, NavigationCell b,
            out int x0, out int x1, out int y0, out int y1)
        {
            int tilesX = WidthCm / Heightfield.TileCm;
            int tilesY = HeightCm / Heightfield.TileCm;
            x0 = Math.Max(0, Math.Min(a.RegionX, b.RegionX) - 1);
            x1 = Math.Min(tilesX - 1, Math.Max(a.RegionX, b.RegionX) + 1);
            y0 = Math.Max(0, Math.Min(a.RegionY, b.RegionY) - 1);
            y1 = Math.Min(tilesY - 1, Math.Max(a.RegionY, b.RegionY) + 1);
        }

        // Diagnostics and test surface: the shared index for a window.
        // Contents are identical to a per-group enumeration for the same inputs.
        public PortalIndex GetSharedPortalIndex(NavigationCell origin, NavigationCell destination, ushort profile)
        {
            if (groupTopology == null) throw new InvalidOperationException("Group navigation is not bound.");
            ComputePortalWindow(origin, destination, out int x0, out int x1, out int y0, out int y1);
            uint terrainRevision = TerrainRevision;
            uint navigationRevision = PublishedNavigationRevision;
            if (!portalCacheValid || terrainRevision != portalCacheTerrainRevision ||
                navigationRevision != portalCacheNavigationRevision)
            {
                portalCache.Clear();
                portalCacheTerrainRevision = terrainRevision;
                portalCacheNavigationRevision = navigationRevision;
                portalCacheValid = true;
            }
            var key = new PortalWindowKey(x0, x1, y0, y1, profile, terrainRevision, navigationRevision);
            if (!portalCache.TryGetValue(key, out PortalIndex shared))
            {
                var portals = new List<NavigationPortal>();
                for (int ry = y0; ry <= y1; ry++)
                for (int rx = x0; rx <= x1; rx++)
                {
                    if (rx + 1 <= x1) AddEdgePortals(groupTopology, portals, rx, ry, rx + 1, ry, profile);
                    if (ry + 1 <= y1) AddEdgePortals(groupTopology, portals, rx, ry, rx, ry + 1, profile);
                }
                shared = new PortalIndex(portals.ToArray(), x0, x1, y0, y1);
                portalCache.Add(key, shared);
            }
            return shared;
        }

        // Diagnostics and test surface: distinct shared windows cached for the current revisions.
        public int PortalCacheSize => portalCache.Count;

        private static void AddEdgePortals(IRegionalNavigation topology, List<NavigationPortal> portals, int ax, int ay, int bx, int by, ushort profile)
        {
            for (int offset = 0; offset < FlowField.Side; offset++)
            {
                NavigationCell from, to;
                if (bx == ax + 1)
                {
                    from = new NavigationCell(ax, ay, offset * FlowField.Side + FlowField.Side - 1);
                    to = new NavigationCell(bx, by, offset * FlowField.Side);
                }
                else
                {
                    from = new NavigationCell(ax, ay, (FlowField.Side - 1) * FlowField.Side + offset);
                    to = new NavigationCell(bx, by, offset);
                }
                var forward = new NavigationPortal(from, to);
                if (topology.CanCrossPortal(forward, profile)) portals.Add(forward);
                var backward = new NavigationPortal(to, from);
                if (topology.CanCrossPortal(backward, profile)) portals.Add(backward);
            }
        }

        private void ProcessGroups()
        {
            if (groupCache == null) return;
            if (groups.Count > 0)
            {
                groupScratch.Clear();
                foreach (var entry in groups)
                    if (entry.Value.Members.Count == 0) groupScratch.Add(entry.Key);
                foreach (long key in groupScratch) groups.Remove(key);
                if (groups.Count == 0) return;
                // Rebuilds run on a deterministic schedule: stable group order,
                // at most GroupRebuildQuota per tick. Deferred groups keep their
                // stale route and hold this tick; they rebuild on a later tick.
                // This spreads the per-edit rebuild storm instead of paying
                // every group in the first tick after an edit.
                int rebuilt = 0;
                foreach (var group in groups.Values)
                {
                    if (group.NeedsRebuild && rebuilt < GroupRebuildQuota)
                    {
                        RebuildGroupRoute(group);
                        rebuilt++;
                    }
                    if (!group.NeedsRebuild) group.Route.Process(GroupSearchQuota);
                }
                groupCache.Process(GroupFieldQuota);
                occupiedCells.Clear();
                claimedCells.Clear();
                foreach (var group in groups.Values)
                {
                    foreach (var entry in group.Members)
                    {
                        if (entry.Value.Arrived) continue;
                        int slot = slots[entry.Key];
                        var cell = CellOf(x[slot], y[slot]);
                        entry.Value.Cell = cell;
                        occupiedCells.Add(cell);
                    }
                }
                foreach (var group in groups.Values) SteerGroup(group);
                groupScratch.Clear();
                foreach (var entry in groups)
                {
                    bool done = true;
                    foreach (var member in entry.Value.Members.Values)
                    {
                        if (!member.Arrived) { done = false; break; }
                    }
                    if (done) groupScratch.Add(entry.Key);
                }
                foreach (long key in groupScratch) groups.Remove(key);
            }
        }

        private void RebuildGroupRoute(GroupState group)
        {
            group.NeedsRebuild = false;
            group.Route = new GroupRoute(groupTopology, groupCache, group.Origin, group.Destination,
                group.Profile, GetSharedPortalIndex(group.Origin, group.Destination, group.Profile));
            foreach (var member in group.Members.Values)
            {
                member.Leg = 0;
            }
        }

        private void SteerGroup(GroupState group)
        {
            int speed = groupBinding.SpeedsMmPerSec[group.Profile];
            bool stale = false;
            foreach (var entry in group.Members)
            {
                GroupMemberState member = entry.Value;
                if (member.Arrived) continue;
                int slot = slots[entry.Key];
                int leg = member.Leg;
                RouteMove move = FollowMember(group, entry.Key, member, ref leg);
                switch (move)
                {
                    case RouteMove.Step:
                    case RouteMove.CrossPortal:
                        member.Leg = leg;
                        break;
                    case RouteMove.Arrived:
                        long arrivalDx = (long)group.DestX - x[slot];
                        long arrivalDy = (long)group.DestY - y[slot];
                        if (arrivalDx * arrivalDx + arrivalDy * arrivalDy <=
                            (long)GroupArrivalRadiusCm * GroupArrivalRadiusCm)
                        {
                            member.Arrived = true;
                            occupiedCells.Remove(member.Cell);
                            vx[slot] = 0;
                            vy[slot] = 0;
                        }
                        else
                        {
                            SteerToward(slot, group.DestX, group.DestY, ScaledSpeed(slot, group.Profile, speed));
                        }
                        break;
                    case RouteMove.Waiting:
                    case RouteMove.Unreachable:
                        vx[slot] = 0;
                        vy[slot] = 0;
                        break;
                    case RouteMove.Stale:
                        stale = true;
                        vx[slot] = 0;
                        vy[slot] = 0;
                        break;
                }
            }
            if (stale) group.NeedsRebuild = true;
        }

        private RouteMove FollowMember(GroupState group, uint unitId, GroupMemberState member, ref int leg)
        {
            NavigationCell next;
            RouteMove move = group.Route.Follow(member.Cell, ref leg, out next);
            if (move == RouteMove.Unreachable && group.Route.TryLegForRegion(member.Cell, out int regionalLeg))
            {
                leg = regionalLeg;
                move = group.Route.Follow(member.Cell, ref leg, out next);
            }
            if ((move == RouteMove.Step || move == RouteMove.CrossPortal) &&
                (occupiedCells.Contains(next) || !claimedCells.Add(next)))
                return RouteMove.Waiting;
            if (move == RouteMove.Step || move == RouteMove.CrossPortal)
            {
                member.Cell = next;
                CellCenter(next, out int tx, out int ty);
                SteerToward(slots[unitId], tx, ty,
                    ScaledSpeed(slots[unitId], group.Profile, groupBinding.SpeedsMmPerSec[group.Profile]));
            }
            return move;
        }

        // Owner-decided unified speed rule (ADR-001): group steering scales
        // the profile speed by the terrain factor under the member, matching
        // the gameplay speed table. Blocked ground (0 percent) holds the member.
        private int ScaledSpeed(int slot, ushort profile, int baseMmPerSec)
        {
            int percent = groupBinding.Costs.SpeedPercent(
                groupBinding.BaseProfile(x[slot], y[slot]), (Locomotion)profile);
            return (int)((long)baseMmPerSec * percent / 100);
        }

        private void SteerToward(int slot, int tx, int ty, int speedMmPerSec)
        {
            SteerToward(x[slot], y[slot], tx, ty, speedMmPerSec, 1f / SimMath.TickRate, out vx[slot], out vy[slot]);
        }

        private static void SteerToward(int x, int y, int tx, int ty, int speedMmPerSec, float dt,
            out int vx, out int vy)
        {
            int unitsPerCm = (int)Math.Round(10d / dt);
            vx = (int)Math.Clamp(((long)tx - x) * unitsPerCm, -speedMmPerSec, speedMmPerSec);
            vy = (int)Math.Clamp(((long)ty - y) * unitsPerCm, -speedMmPerSec, speedMmPerSec);
        }

        private void WriteGroups(BinaryWriter writer)
        {
            if (groupCache == null && groups.Count == 0) return;
            writer.Write(GroupSectionMagic);
            writer.Write(groups.Count);
            foreach (var entry in groups)
            {
                GroupState group = entry.Value;
                writer.Write(group.Player);
                writer.Write(group.GroupId);
                writer.Write(group.Profile);
                writer.Write(group.Origin.RegionX);
                writer.Write(group.Origin.RegionY);
                writer.Write(group.Origin.Cell);
                writer.Write(group.Destination.RegionX);
                writer.Write(group.Destination.RegionY);
                writer.Write(group.Destination.Cell);
                writer.Write(group.DestX);
                writer.Write(group.DestY);
                writer.Write(group.Members.Count);
                foreach (var member in entry.Value.Members)
                {
                    writer.Write(member.Key);
                    writer.Write(member.Value.Leg);
                    writer.Write(member.Value.Arrived);
                    writer.Write(member.Value.Cell.RegionX);
                    writer.Write(member.Value.Cell.RegionY);
                    writer.Write(member.Value.Cell.Cell);
                }
            }
            writer.Write(groupBinding.SpeedsMmPerSec.Length);
            foreach (int speed in groupBinding.SpeedsMmPerSec) writer.Write(speed);
            groupCache.WriteState(writer);
            foreach (var entry in groups) entry.Value.Route.WriteState(writer);
            WriteDirect(writer);
        }

        private const int DirectSectionMagic = 0x4449524D;

        private void WriteDirect(BinaryWriter writer)
        {
            if (directMoves.Count == 0) return;
            writer.Write(DirectSectionMagic);
            writer.Write(directMoves.Count);
            foreach (var entry in directMoves)
            {
                writer.Write(entry.Key);
                writer.Write(entry.Value.X);
                writer.Write(entry.Value.Y);
                writer.Write(entry.Value.Profile);
                writer.Write(entry.Value.Legs.Count);
                foreach (DirectLeg leg in entry.Value.Legs)
                {
                    writer.Write(leg.X);
                    writer.Write(leg.Y);
                    writer.Write(leg.Profile);
                }
            }
        }

        private void ReadDirect(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0) throw new InvalidDataException("Invalid direct-move count.");
            for (int i = 0; i < count; i++)
            {
                uint unit = reader.ReadUInt32();
                int x = reader.ReadInt32();
                int y = reader.ReadInt32();
                ushort profile = reader.ReadUInt16();
                int legs = reader.ReadInt32();
                if (!slots.TryGetValue(unit, out _) || profile >= TerrainCosts.LocomotionCount ||
                    (uint)x >= (uint)WidthCm || (uint)y >= (uint)HeightCm || legs < 0)
                    throw new InvalidDataException("Invalid direct-move entry.");
                var restored = new DirectOrder { X = x, Y = y, Profile = profile };
                for (int l = 0; l < legs; l++)
                {
                    int lx = reader.ReadInt32();
                    int ly = reader.ReadInt32();
                    ushort lp = reader.ReadUInt16();
                    if (lp >= TerrainCosts.LocomotionCount ||
                        (uint)lx >= (uint)WidthCm || (uint)ly >= (uint)HeightCm)
                        throw new InvalidDataException("Invalid direct-move leg.");
                    DirectLeg leg;
                    leg.X = lx;
                    leg.Y = ly;
                    leg.Profile = lp;
                    restored.Legs.Enqueue(leg);
                }
                directMoves.Add(unit, restored);
            }
        }

        private void ReadGroups(BinaryReader reader, GroupNavigationBinding binding)
        {
            int groupCount = reader.ReadInt32();
            if (groupCount < 0) throw new InvalidDataException("Invalid group count.");
            if (binding == null)
                throw new InvalidDataException("A navigation binding is required to restore group orders.");
            BindGroupNavigation(binding);
            var restored = new List<KeyValuePair<long, GroupState>>();
            for (int i = 0; i < groupCount; i++)
            {
                byte player = reader.ReadByte();
                int groupId = reader.ReadInt32();
                ushort profile = reader.ReadUInt16();
                var origin = new NavigationCell(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                var destination = new NavigationCell(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                int destX = reader.ReadInt32();
                int destY = reader.ReadInt32();
                int memberCount = reader.ReadInt32();
                if (player == byte.MaxValue || groupId <= 0 || profile >= TerrainCosts.LocomotionCount ||
                    memberCount <= 0 || (uint)destX >= (uint)WidthCm || (uint)destY >= (uint)HeightCm)
                    throw new InvalidDataException("Invalid group order.");
                var group = new GroupState(player, groupId, profile, origin, destination, destX, destY);
                for (int m = 0; m < memberCount; m++)
                {
                    uint unitId = reader.ReadUInt32();
                    int leg = reader.ReadInt32();
                    bool arrived = reader.ReadBoolean();
                    var cell = new NavigationCell(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                    if (!slots.ContainsKey(unitId) || leg < 0) throw new InvalidDataException("Invalid group member.");
                    var state = new GroupMemberState { Leg = leg, Cell = cell, Arrived = arrived };
                    group.Members.Add(unitId, state);
                    memberGroup[unitId] = GroupKey(player, groupId);
                }
                restored.Add(new KeyValuePair<long, GroupState>(GroupKey(player, groupId), group));
            }
            int speedCount = reader.ReadInt32();
            if (speedCount != TerrainCosts.LocomotionCount) throw new InvalidDataException("Invalid group speeds.");
            for (int s = 0; s < speedCount; s++)
                if (reader.ReadInt32() != groupBinding.SpeedsMmPerSec[s])
                    throw new InvalidDataException("Group navigation speeds do not match the binding.");
            groupCache.ReadState(reader, groupTopology);
            foreach (var entry in restored)
            {
                GroupState group = entry.Value;
                groups.Add(entry.Key, group);
                group.Route = new GroupRoute(groupTopology, groupCache, group.Origin, group.Destination,
                    group.Profile, GetSharedPortalIndex(group.Origin, group.Destination, group.Profile));
                group.Route.ReadState(reader);
            }
        }

        private string CompareGroups(Simulation other)
        {
            if (groups.Count != other.groups.Count) return "group count";
            foreach (var entry in groups)
            {
                if (!other.groups.TryGetValue(entry.Key, out GroupState right)) return "group " + entry.Key + " missing";
                GroupState left = entry.Value;
                if (left.Player != right.Player || left.Profile != right.Profile ||
                    !left.Origin.Equals(right.Origin) || !left.Destination.Equals(right.Destination) ||
                    left.DestX != right.DestX || left.DestY != right.DestY) return "group " + entry.Key + " order";
                if (left.Members.Count != right.Members.Count) return "group " + entry.Key + " membership";
                foreach (var member in left.Members)
                {
                    if (!right.Members.TryGetValue(member.Key, out GroupMemberState otherMember))
                        return "group " + entry.Key + " member " + member.Key;
                    if (member.Value.Leg != otherMember.Leg || member.Value.Arrived != otherMember.Arrived ||
                        !member.Value.Cell.Equals(otherMember.Cell))
                        return "group " + entry.Key + " member " + member.Key + " progress";
                }
            }
            if ((groupBinding == null) != (other.groupBinding == null)) return "group navigation binding";
            if (groupBinding != null)
            {
                for (int s = 0; s < groupBinding.SpeedsMmPerSec.Length; s++)
                    if (groupBinding.SpeedsMmPerSec[s] != other.groupBinding.SpeedsMmPerSec[s])
                        return "group speeds";
                using var leftBytes = new MemoryStream();
                using var rightBytes = new MemoryStream();
                using (var leftWriter = new BinaryWriter(leftBytes, System.Text.Encoding.UTF8, leaveOpen: true))
                    groupCache.WriteState(leftWriter);
                using (var rightWriter = new BinaryWriter(rightBytes, System.Text.Encoding.UTF8, leaveOpen: true))
                    other.groupCache.WriteState(rightWriter);
                if (!leftBytes.ToArray().AsSpan().SequenceEqual(rightBytes.ToArray()))
                    return "navigation cache";
            }
            return null;
        }
    }
}
