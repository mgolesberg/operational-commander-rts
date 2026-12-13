// Live unit tracking. Units are pinned by CENTER-bottom + yaw, not by
// corner: every proximity/pathing query needs the center, and deriving it
// from a corner costs a rotate-by-yaw per query per unit. Orientation is a
// single yaw float (radians); full quaternions are overkill for ground
// units. Footprints are circles (radius): circle tests beat rect tests,
// and rect+orientation can return later for building placement if needed.
// Queries run against a uniform grid rebuilt per frame: O(n) rebuild,
// O(cells in radius) per query. Pure C#, no allocations after setup.
using System;

namespace OCP
{
    public struct TrackedUnit
    {
        public int id;
        public float x;
        public float z;
        public float yaw;
        public float radius;
    }

    internal interface IUnitPositionRegistry
    {
        int Count { get; }
        bool TryGet(int id, out TrackedUnit unit);
        TrackedUnit Slot(int slot);
        int SlotOf(int id);
        void Place(int id, float x, float z, float yaw);
        bool TryAdvance(ref TrackedUnit unit, double vx, double vz, float dt, ITerrainQueries terrain);
        void Stop(int id);
        void CommitPose(TrackedUnit unit);
        void Remove(int id);
        void Rebuild();
        int Query(float x, float z, float radius, int[] results, int maxResults);
    }

    public sealed class UnitTracker : IUnitPositionRegistry
    {
        readonly int maxUnits;
        readonly TrackedUnit[] units; // dense, [0, count)
        readonly int[] idToIndex; // id -> dense slot, -1 = free
        readonly int[] freeIds; // stack of recyclable ids
        readonly int[] cellStart;
        readonly int[] cellCursor;
        readonly int[] cellEntries;
        readonly float minX;
        readonly float minZ;
        readonly float cellSize;
        readonly int nx;
        readonly int nz;
        int count;
        int freeCount;

        public int Count
        {
            get { return count; }
        }

        public UnitTracker(int maxUnits, float minX, float minZ, float cellSize, int nx, int nz)
        {
            this.maxUnits = maxUnits;
            this.minX = minX;
            this.minZ = minZ;
            this.cellSize = cellSize;
            this.nx = nx;
            this.nz = nz;
            units = new TrackedUnit[maxUnits];
            idToIndex = new int[maxUnits];
            freeIds = new int[maxUnits];
            for (var i = 0; i < maxUnits; i++)
            {
                idToIndex[i] = -1;
                freeIds[i] = maxUnits - 1 - i;
            }
            freeCount = maxUnits;
            cellStart = new int[nx * nz + 1];
            cellCursor = new int[nx * nz];
            cellEntries = new int[maxUnits];
        }

        // Returns the unit id, or -1 when full.
        public int Add(float x, float z, float yaw, float radius)
        {
            if (freeCount == 0 || count >= maxUnits)
                return -1;
            var id = freeIds[--freeCount];
            TrackedUnit unit;
            unit.id = id;
            unit.x = x;
            unit.z = z;
            unit.yaw = yaw;
            unit.radius = radius;
            units[count] = unit;
            idToIndex[id] = count;
            count++;
            return id;
        }

        void IUnitPositionRegistry.Place(int id, float x, float z, float yaw) => Move(id, x, z, yaw);

        void IUnitPositionRegistry.Stop(int id) { }

        void IUnitPositionRegistry.CommitPose(TrackedUnit unit) => Move(unit.id, unit.x, unit.z, unit.yaw);

        bool IUnitPositionRegistry.TryAdvance(ref TrackedUnit unit, double vx, double vz, float dt, ITerrainQueries terrain)
        {
            float x = Math.Clamp(unit.x + (float)(vx * dt / 1000d), 0f, terrain.Width);
            float z = Math.Clamp(unit.z + (float)(vz * dt / 1000d), 0f, terrain.Height);
            if (!terrain.CanTraverse(unit.x, unit.z, x, z))
                return false;
            unit.x = x;
            unit.z = z;
            return true;
        }

        public void Move(int id, float x, float z, float yaw)
        {
            if (id < 0 || id >= maxUnits)
                return;
            var slot = idToIndex[id];
            if (slot < 0)
                return;
            units[slot].x = x;
            units[slot].z = z;
            units[slot].yaw = yaw;
        }

        public void Remove(int id)
        {
            if (id < 0 || id >= maxUnits)
                return;
            var slot = idToIndex[id];
            if (slot < 0)
                return;
            count--;
            if (slot != count)
            {
                units[slot] = units[count];
                idToIndex[units[slot].id] = slot;
            }
            idToIndex[id] = -1;
            freeIds[freeCount++] = id;
        }

        public bool TryGet(int id, out TrackedUnit unit)
        {
            if (id >= 0 && id < maxUnits && idToIndex[id] >= 0)
            {
                unit = units[idToIndex[id]];
                return true;
            }
            unit = new TrackedUnit();
            return false;
        }

        public TrackedUnit Slot(int slot)
        {
            return units[slot];
        }

        // Dense slot for a unit id, or -1 when absent. Firers need their
        // slot for DirectFire excludeIndex (bodies resolve in slot order).
        public int SlotOf(int id)
        {
            if (id < 0 || id >= maxUnits)
                return -1;
            return idToIndex[id];
        }

        // Rebuild the grid after moves, before queries.
        public void Rebuild()
        {
            var cells = nx * nz;
            for (var i = 0; i <= cells; i++)
                cellStart[i] = 0;
            for (var s = 0; s < count; s++)
            {
                var c = CellOf(units[s].x, units[s].z);
                cellStart[c + 1]++;
            }
            for (var c = 0; c < cells; c++)
                cellStart[c + 1] += cellStart[c];
            Array.Copy(cellStart, 0, cellCursor, 0, cells);
            for (var s = 0; s < count; s++)
            {
                var c = CellOf(units[s].x, units[s].z);
                cellEntries[cellCursor[c]++] = s;
            }
        }

        int CellOf(float x, float z)
        {
            var ix = (int)((x - minX) / cellSize);
            var iz = (int)((z - minZ) / cellSize);
            if (ix < 0)
                ix = 0;
            else if (ix >= nx)
                ix = nx - 1;
            if (iz < 0)
                iz = 0;
            else if (iz >= nz)
                iz = nz - 1;
            return ix + iz * nx;
        }

        // Unit slot indices whose circles touch the query circle. Slots stay
        // valid until the next Add/Remove (swap-remove moves occupants).
        public int Query(float x, float z, float radius, int[] results, int maxResults)
        {
            var found = 0;
            var ix0 = (int)((x - radius - minX) / cellSize);
            var ix1 = (int)((x + radius - minX) / cellSize);
            var iz0 = (int)((z - radius - minZ) / cellSize);
            var iz1 = (int)((z + radius - minZ) / cellSize);
            if (ix0 < 0)
                ix0 = 0;
            if (iz0 < 0)
                iz0 = 0;
            if (ix1 >= nx)
                ix1 = nx - 1;
            if (iz1 >= nz)
                iz1 = nz - 1;
            for (var iz = iz0; iz <= iz1 && found < maxResults; iz++)
            {
                for (var ix = ix0; ix <= ix1 && found < maxResults; ix++)
                {
                    var c = ix + iz * nx;
                    for (var e = cellStart[c]; e < cellStart[c + 1] && found < maxResults; e++)
                    {
                        var unit = units[cellEntries[e]];
                        var dx = unit.x - x;
                        var dz = unit.z - z;
                        var reach = radius + unit.radius;
                        if (dx * dx + dz * dz <= reach * reach)
                            results[found++] = cellEntries[e];
                    }
                }
            }
            return found;
        }
    }
}
