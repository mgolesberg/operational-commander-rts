using System;
using System.Collections.Generic;
using System.IO;

namespace Sim.Core
{
    public readonly struct FlowFieldKey : IEquatable<FlowFieldKey>
    {
        public readonly int RegionX, RegionY, ExitCell;
        public readonly ushort Profile;
        public readonly uint Revision;

        public FlowFieldKey(int regionX, int regionY, int exitCell, ushort profile, uint revision)
        {
            if ((uint)exitCell >= FlowField.Cells) throw new ArgumentOutOfRangeException(nameof(exitCell));
            RegionX = regionX;
            RegionY = regionY;
            ExitCell = exitCell;
            Profile = profile;
            Revision = revision;
        }

        public bool Equals(FlowFieldKey other) => RegionX == other.RegionX && RegionY == other.RegionY &&
            ExitCell == other.ExitCell && Profile == other.Profile && Revision == other.Revision;
        public override bool Equals(object obj) => obj is FlowFieldKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(RegionX, RegionY, ExitCell, Profile, Revision);
    }

    // Topology is sampled for a specific profile and revision. A zero cost is impassable.
    public interface INavigationRegion
    {
        ushort EntryCost(int cell);
        bool CanCross(int from, int to);
    }

    public sealed class FlowField
    {
        public const int CellCm = 1000;
        public const int Side = Heightfield.TileCm / CellCm;
        public const int Cells = Side * Side;
        private readonly uint[] integration;
        private readonly byte[] directions;

        internal FlowField(uint[] integration, byte[] directions)
        {
            this.integration = integration;
            this.directions = directions;
        }

        public uint Cost(int cell) => integration[cell];

        internal uint Integration(int cell) => integration[cell];

        internal byte Direction(int cell) => directions[cell];

        public bool TryNext(int cell, out int next)
        {
            switch (directions[cell])
            {
                case 1: next = cell - Side; return true;
                case 2: next = cell - 1; return true;
                case 3: next = cell + 1; return true;
                case 4: next = cell + Side; return true;
                default: next = cell; return false;
            }
        }
    }

    public sealed class FlowFieldCache
    {
        private sealed class Build
        {
            private const int Side = FlowField.Side;
            private readonly INavigationRegion topology;
            internal readonly uint[] costs = new uint[FlowField.Cells];
            internal readonly byte[] directions = new byte[FlowField.Cells];
            internal readonly int[] heap = new int[FlowField.Cells];
            internal readonly int[] positions = new int[FlowField.Cells];
            // Entry costs are immutable for the build's pinned revision, so each
            // cell queries the topology once instead of once per relaxation.
            private readonly ushort[] entry = new ushort[FlowField.Cells];
            private readonly bool[] entryReady = new bool[FlowField.Cells];
            internal int count;

            internal Build(INavigationRegion topology, int goal)
            {
                this.topology = topology;
                Array.Fill(costs, uint.MaxValue);
                Array.Fill(positions, -1);
                if (topology.EntryCost(goal) > 0)
                {
                    costs[goal] = 0;
                    PushOrDecrease(goal);
                }
            }

            internal bool Pending => count > 0;
            internal FlowField Result() => new FlowField(costs, directions);

            internal void Expand()
            {
                int cell = Pop();
                int x = cell % Side;
                int y = cell / Side;
                if (y > 0) Relax(cell - Side, cell, 4);
                if (x > 0) Relax(cell - 1, cell, 3);
                if (x < Side - 1) Relax(cell + 1, cell, 2);
                if (y < Side - 1) Relax(cell + Side, cell, 1);
            }

            private ushort Entry(int cell)
            {
                if (!entryReady[cell])
                {
                    entry[cell] = topology.EntryCost(cell);
                    entryReady[cell] = true;
                }
                return entry[cell];
            }

            private void Relax(int from, int to, byte direction)
            {
                ushort cost = Entry(to);
                if (Entry(from) == 0 || cost == 0 || !topology.CanCross(from, to)) return;
                uint total = costs[to] + cost;
                if (total < costs[from])
                {
                    costs[from] = total;
                    directions[from] = direction;
                    PushOrDecrease(from);
                }
                else if (total == costs[from] && direction < directions[from]) directions[from] = direction;
            }

            private bool Before(int a, int b) => costs[a] < costs[b] || (costs[a] == costs[b] && a < b);

            private void PushOrDecrease(int cell)
            {
                int index = positions[cell];
                if (index < 0) index = count++;
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (!Before(cell, heap[parent])) break;
                    heap[index] = heap[parent];
                    positions[heap[index]] = index;
                    index = parent;
                }
                heap[index] = cell;
                positions[cell] = index;
            }

            private int Pop()
            {
                int first = heap[0];
                int tail = heap[--count];
                positions[first] = -1;
                if (count == 0) return first;
                int index = 0;
                while (index * 2 + 1 < count)
                {
                    int child = index * 2 + 1;
                    if (child + 1 < count && Before(heap[child + 1], heap[child])) child++;
                    if (!Before(heap[child], tail)) break;
                    heap[index] = heap[child];
                    positions[heap[index]] = index;
                    index = child;
                }
                heap[index] = tail;
                positions[tail] = index;
                return first;
            }
        }

        private readonly int capacity;
        private readonly Queue<(FlowFieldKey Key, INavigationRegion Topology)> queue =
            new Queue<(FlowFieldKey, INavigationRegion)>();
        private readonly HashSet<FlowFieldKey> pending = new HashSet<FlowFieldKey>();
        private readonly Queue<FlowFieldKey> publicationOrder = new Queue<FlowFieldKey>();
        private readonly Dictionary<FlowFieldKey, FlowField> fields = new Dictionary<FlowFieldKey, FlowField>();
        private Build building;
        private readonly IRegionalNavigation topology;

        public FlowFieldCache(int capacity = 64, IRegionalNavigation topology = null)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            this.topology = topology;
        }

        public uint Revision { get; private set; }
        internal bool IsRegional => topology != null;
        internal bool Uses(IRegionalNavigation navigation) => topology == navigation;

        private bool KeyIsCurrent(FlowFieldKey key) => topology == null
            ? key.Revision == Revision
            : key.Revision == topology.RegionRevision(key.RegionX, key.RegionY)
                && topology.IsRegionReady(key.RegionX, key.RegionY);

        public int Backlog => pending.Count;
        public int PublishedCount => fields.Count;

        // Requests are submitted in the simulation's stable group order. The caller retries a full queue.
        public bool Request(FlowFieldKey key, INavigationRegion topology)
        {
            if (topology == null) throw new ArgumentNullException(nameof(topology));
            if (!KeyIsCurrent(key)) return false;
            if (fields.ContainsKey(key) || pending.Contains(key)) return true;
            if (pending.Count == capacity) return false;
            pending.Add(key);
            queue.Enqueue((key, topology));
            return true;
        }

        public bool TryGet(FlowFieldKey key, out FlowField field)
        {
            field = null;
            return KeyIsCurrent(key) && fields.TryGetValue(key, out field);
        }

        public void Invalidate(uint revision)
        {
            if (revision < Revision) throw new ArgumentOutOfRangeException(nameof(revision));
            if (revision == Revision) return;
            Revision = revision;
            fields.Clear();
            pending.Clear();
            queue.Clear();
            publicationOrder.Clear();
            building = null;
        }

        internal void WriteState(BinaryWriter writer)
        {
            writer.Write(Revision);
            var ordered = new List<FlowFieldKey>(fields.Keys);
            ordered.Sort(CompareKeys);
            writer.Write(ordered.Count);
            foreach (var key in ordered)
            {
                WriteKey(writer, key);
                FlowField field = fields[key];
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(field.Integration(i));
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(field.Direction(i));
            }
            writer.Write(publicationOrder.Count);
            foreach (var key in publicationOrder) WriteKey(writer, key);
            writer.Write(queue.Count);
            foreach (var item in queue) WriteKey(writer, item.Key);
            writer.Write(building != null);
            if (building != null)
            {
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(building.costs[i]);
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(building.directions[i]);
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(building.heap[i]);
                for (int i = 0; i < FlowField.Cells; i++) writer.Write(building.positions[i]);
                writer.Write(building.count);
            }
        }

        internal void ReadState(BinaryReader reader, IRegionalNavigation navigation)
        {
            if (navigation == null) throw new ArgumentNullException(nameof(navigation));
            uint revision = reader.ReadUInt32();
            int fieldCount = reader.ReadInt32();
            if (fieldCount < 0 || fieldCount > capacity) throw new InvalidDataException("Invalid field count.");
            var restored = new Dictionary<FlowFieldKey, FlowField>(fieldCount);
            for (int f = 0; f < fieldCount; f++)
            {
                var key = ReadKey(reader);
                var costs = new uint[FlowField.Cells];
                for (int i = 0; i < costs.Length; i++) costs[i] = reader.ReadUInt32();
                var directions = new byte[FlowField.Cells];
                int read = 0;
                while (read < directions.Length)
                {
                    int got = reader.Read(directions, read, directions.Length - read);
                    if (got == 0) throw new EndOfStreamException();
                    read += got;
                }
                restored.Add(key, new FlowField(costs, directions));
            }
            int publishedCount = reader.ReadInt32();
            if (publishedCount != fieldCount) throw new InvalidDataException("Invalid publication order.");
            var restoredOrder = new Queue<FlowFieldKey>();
            for (int i = 0; i < publishedCount; i++) restoredOrder.Enqueue(ReadKey(reader));
            int queuedCount = reader.ReadInt32();
            if (queuedCount < 0 || queuedCount > capacity) throw new InvalidDataException("Invalid field backlog.");
            var restoredQueue = new Queue<(FlowFieldKey Key, INavigationRegion Topology)>();
            var restoredPending = new HashSet<FlowFieldKey>();
            for (int i = 0; i < queuedCount; i++)
            {
                var key = ReadKey(reader);
                if (!restoredPending.Add(key)) throw new InvalidDataException("Repeated field request.");
                restoredQueue.Enqueue((key, navigation.Region(key.RegionX, key.RegionY, key.Profile)));
            }
            Build restoredBuild = null;
            if (reader.ReadBoolean())
            {
                if (restoredQueue.Count == 0) throw new InvalidDataException("Invalid field build.");
                var costs = new uint[FlowField.Cells];
                for (int i = 0; i < costs.Length; i++) costs[i] = reader.ReadUInt32();
                var directions = new byte[FlowField.Cells];
                int read = 0;
                while (read < directions.Length)
                {
                    int got = reader.Read(directions, read, directions.Length - read);
                    if (got == 0) throw new EndOfStreamException();
                    read += got;
                }
                var heap = new int[FlowField.Cells];
                for (int i = 0; i < heap.Length; i++) heap[i] = reader.ReadInt32();
                var positions = new int[FlowField.Cells];
                for (int i = 0; i < positions.Length; i++) positions[i] = reader.ReadInt32();
                int count = reader.ReadInt32();
                if (count < 0 || count > FlowField.Cells) throw new InvalidDataException("Invalid field heap.");
                var head = restoredQueue.Peek();
                restoredBuild = new Build(head.Topology, head.Key.ExitCell);
                Array.Copy(costs, restoredBuild.costs, costs.Length);
                Array.Copy(directions, restoredBuild.directions, directions.Length);
                Array.Copy(heap, restoredBuild.heap, heap.Length);
                Array.Copy(positions, restoredBuild.positions, positions.Length);
                restoredBuild.count = count;
            }
            fields.Clear();
            foreach (var entry in restored) fields.Add(entry.Key, entry.Value);
            publicationOrder.Clear();
            foreach (var key in restoredOrder) publicationOrder.Enqueue(key);
            queue.Clear();
            pending.Clear();
            foreach (var item in restoredQueue)
            {
                queue.Enqueue(item);
                pending.Add(item.Key);
            }
            building = restoredBuild;
            Revision = revision;
        }

        private static int CompareKeys(FlowFieldKey left, FlowFieldKey right)
        {
            int compare = left.RegionY.CompareTo(right.RegionY);
            if (compare != 0) return compare;
            compare = left.RegionX.CompareTo(right.RegionX);
            if (compare != 0) return compare;
            compare = left.ExitCell.CompareTo(right.ExitCell);
            if (compare != 0) return compare;
            compare = left.Profile.CompareTo(right.Profile);
            return compare != 0 ? compare : left.Revision.CompareTo(right.Revision);
        }

        private static void WriteKey(BinaryWriter writer, FlowFieldKey key)
        {
            writer.Write(key.RegionX);
            writer.Write(key.RegionY);
            writer.Write(key.ExitCell);
            writer.Write(key.Profile);
            writer.Write(key.Revision);
        }

        private static FlowFieldKey ReadKey(BinaryReader reader) =>
            new FlowFieldKey(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                reader.ReadUInt16(), reader.ReadUInt32());

        public int Process(int workQuota)
        {
            if (workQuota < 0) throw new ArgumentOutOfRangeException(nameof(workQuota));
            int work = 0;
            while (work < workQuota && queue.Count > 0)
            {
                var item = queue.Peek();
                if (!KeyIsCurrent(item.Key))
                {
                    queue.Dequeue();
                    pending.Remove(item.Key);
                    building = null;
                    work++;
                    continue;
                }
                if (building == null)
                {
                    building = new Build(item.Topology, item.Key.ExitCell);
                    work++;
                }
                else
                {
                    building.Expand();
                    work++;
                }
                if (building.Pending) continue;
                if (fields.Count == capacity) fields.Remove(publicationOrder.Dequeue());
                fields.Add(item.Key, building.Result());
                publicationOrder.Enqueue(item.Key);
                queue.Dequeue();
                pending.Remove(item.Key);
                building = null;
            }
            return work;
        }
    }
}
