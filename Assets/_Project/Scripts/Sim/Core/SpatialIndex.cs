using System;
using System.Collections.Generic;

namespace Sim.Core
{
    // Inclusive bounds conservatively cover an object's extents.
    public readonly struct BoundsCm
    {
        public readonly int MinX, MinY, MaxX, MaxY;

        public BoundsCm(int minX, int minY, int maxX, int maxY)
        {
            if (minX > maxX || minY > maxY) throw new ArgumentException("Inverted spatial bounds.");
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public bool Intersects(BoundsCm other) =>
            MinX <= other.MaxX && other.MinX <= MaxX && MinY <= other.MaxY && other.MinY <= MaxY;
    }

    public sealed class SpatialIndex
    {
        private sealed class Grid
        {
            private readonly int size;
            private readonly Dictionary<long, List<uint>> cells = new Dictionary<long, List<uint>>();
            private readonly Stack<List<uint>> pool = new Stack<List<uint>>();

            internal Grid(int size) => this.size = size;

            private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

            internal BoundsCm CellBounds(BoundsCm bounds) => size == 1000
                ? new BoundsCm(SimMath.FloorDivide(bounds.MinX, 1000), SimMath.FloorDivide(bounds.MinY, 1000),
                    SimMath.FloorDivide(bounds.MaxX, 1000), SimMath.FloorDivide(bounds.MaxY, 1000))
                : new BoundsCm(SimMath.FloorDivide(bounds.MinX, Heightfield.TileCm), SimMath.FloorDivide(bounds.MinY, Heightfield.TileCm),
                    SimMath.FloorDivide(bounds.MaxX, Heightfield.TileCm), SimMath.FloorDivide(bounds.MaxY, Heightfield.TileCm));

            internal void Update(uint id, BoundsCm bounds, bool add)
            {
                for (long y = bounds.MinY; y <= bounds.MaxY; y++)
                for (long x = bounds.MinX; x <= bounds.MaxX; x++)
                {
                    long key = Key((int)x, (int)y);
                    if (add)
                    {
                        if (!cells.TryGetValue(key, out List<uint> occupants))
                        {
                            occupants = pool.Count == 0 ? new List<uint>() : pool.Pop();
                            cells.Add(key, occupants);
                        }
                        occupants.Add(id);
                    }
                    else
                    {
                        List<uint> occupants = cells[key];
                        occupants.Remove(id);
                        if (occupants.Count == 0)
                        {
                            cells.Remove(key);
                            pool.Push(occupants);
                        }
                    }
                }
            }

            internal void CollectCell(int x, int y, List<uint> output)
            {
                if (cells.TryGetValue(Key(x, y), out var occupants)) output.AddRange(occupants);
            }

            internal void Collect(BoundsCm bounds, HashSet<uint> output)
            {
                BoundsCm area = CellBounds(bounds);
                // Large empty rectangles can be cheaper to intersect against occupied cells.
                long columns = (long)area.MaxX - area.MinX + 1;
                long rows = (long)area.MaxY - area.MinY + 1;
                if (rows > cells.Count / columns)
                {
                    foreach (KeyValuePair<long, List<uint>> cell in cells)
                    {
                        int x = (int)(cell.Key >> 32);
                        int y = unchecked((int)cell.Key);
                        if (x >= area.MinX && x <= area.MaxX && y >= area.MinY && y <= area.MaxY)
                            foreach (uint id in cell.Value) output.Add(id);
                    }
                    return;
                }

                for (long y = area.MinY; y <= area.MaxY; y++)
                for (long x = area.MinX; x <= area.MaxX; x++)
                    if (cells.TryGetValue(Key((int)x, (int)y), out List<uint> occupants))
                        foreach (uint id in occupants) output.Add(id);
            }
        }

        private readonly struct Entry
        {
            internal readonly BoundsCm Bounds, Local, Regional;
            internal readonly bool UsesLocal;

            internal Entry(BoundsCm bounds, BoundsCm local, BoundsCm regional, bool usesLocal)
            {
                Bounds = bounds;
                Local = local;
                Regional = regional;
                UsesLocal = usesLocal;
            }
        }

        private readonly Grid local = new Grid(1000);
        private readonly Grid regional = new Grid(Heightfield.TileCm);
        private readonly Dictionary<uint, Entry> byId = new Dictionary<uint, Entry>();
        private readonly HashSet<uint> candidates = new HashSet<uint>();
        private readonly HashSet<uint> largeObjects = new HashSet<uint>();

        public int CandidateCount { get; private set; }

        public void Upsert(uint id, BoundsCm bounds)
        {
            if (id == 0) throw new ArgumentOutOfRangeException(nameof(id));
            BoundsCm localCells = local.CellBounds(bounds);
            BoundsCm regionalCells = regional.CellBounds(bounds);
            // Keep very large objects in the regional grid so they cannot fill the local grid.
            bool useLocal = UsesLocal(localCells);
            if (byId.TryGetValue(id, out Entry old))
            {
                UpdateMembership(regional, id, old.Regional, regionalCells, true, true);
                UpdateMembership(local, id, old.Local, localCells, old.UsesLocal, useLocal);
                if (old.UsesLocal != useLocal)
                {
                    if (useLocal) largeObjects.Remove(id);
                    else largeObjects.Add(id);
                }
            }
            else
            {
                regional.Update(id, regionalCells, true);
                if (useLocal) local.Update(id, localCells, true);
                else largeObjects.Add(id);
            }
            byId[id] = new Entry(bounds, localCells, regionalCells, useLocal);
        }

        private static bool UsesLocal(BoundsCm bounds) =>
            (long)bounds.MaxX - bounds.MinX < 8 && (long)bounds.MaxY - bounds.MinY < 8;

        private static void UpdateMembership(Grid grid, uint id, BoundsCm old, BoundsCm current,
            bool wasPresent, bool isPresent)
        {
            if (wasPresent && isPresent && old.MinX == current.MinX && old.MinY == current.MinY &&
                old.MaxX == current.MaxX && old.MaxY == current.MaxY) return;
            if (wasPresent) grid.Update(id, old, false);
            if (isPresent) grid.Update(id, current, true);
        }

        public bool Remove(uint id)
        {
            if (!byId.TryGetValue(id, out Entry entry)) return false;
            byId.Remove(id);
            regional.Update(id, entry.Regional, false);
            if (entry.UsesLocal) local.Update(id, entry.Local, false);
            else largeObjects.Remove(id);
            return true;
        }

        internal bool HasRegionalOnly => largeObjects.Count != 0;

        internal bool IsRegionalOnly(uint id) => largeObjects.Contains(id);

        internal void CollectRayCell(bool useRegional, int x, int y, List<uint> output)
        {
            output.Clear();
            (useRegional ? regional : local).CollectCell(x, y, output);

        }

        public void Query(BoundsCm bounds, List<uint> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            candidates.Clear();
            if (UsesLocal(local.CellBounds(bounds)))
            {
                local.Collect(bounds, candidates);
                foreach (uint id in largeObjects) candidates.Add(id);
            }
            else regional.Collect(bounds, candidates);
            CandidateCount = candidates.Count;

            results.Clear();
            foreach (uint id in candidates)
                if (bounds.Intersects(byId[id].Bounds)) results.Add(id);
            results.Sort();
        }
    }
}
