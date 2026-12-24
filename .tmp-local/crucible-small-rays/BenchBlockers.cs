using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            const int BenchCellMm = 10000;
            readonly List<uint> benchCell = new List<uint>();
            readonly List<int> benchGathered = new List<int>();
            int[] benchSeen;
            int benchStamp;
            bool benchSharedReady;
            long benchMinX, benchMaxX, benchMinZ, benchMaxZ;

            void BenchSetUpper(ReadOnlySpan<WeaponPoint> points)
            {
                benchSharedReady = false;
                // Endpoints from the normalized and truncated fixed-point ray
                // can differ from the aim point by a few millimeters.
                benchMinX = benchMaxX = points[0].X / 1000;
                benchMinZ = benchMaxZ = points[0].Z / 1000;
                foreach (var point in points)
                {
                    benchMinX = Math.Min(benchMinX, point.X / 1000);
                    benchMaxX = Math.Max(benchMaxX, point.X / 1000);
                    benchMinZ = Math.Min(benchMinZ, point.Z / 1000);
                    benchMaxZ = Math.Max(benchMaxZ, point.Z / 1000);
                }
                benchMinX -= 4;
                benchMinZ -= 4;
                benchMaxX += 4;
                benchMaxZ += 4;
            }

            bool BenchBlockersHit(int id, int target, WeaponPoint point, uint building, SimShot ray, bool upper)
            {
                bool share = global::RayBench.Mode == 2 && upper;
                if (share)
                {
                    if (!benchSharedReady)
                    {
                        benchGathered.Clear();
                        BenchWalkBodyCells(id, target, point, building, ray,
                            benchMinX, benchMaxX, benchMinZ, benchMaxZ, gather: true);
                        benchSharedReady = true;
                    }
                    foreach (int blocker in benchGathered)
                        if (tracker.TryGet(blocker, out var unit) && BenchTestBody(id, target, point, building, ray, unit))
                            return true;
                    return false;
                }

                nativePositions.Rebuild();
                var index = nativePositions.BenchBlockers;
                if (index.HasRegionalOnly) throw new InvalidOperationException("Regional-only benchmark body.");
                benchSeen ??= new int[maxUnits];
                int stamp = ++benchStamp;
                if (global::RayBench.Counts) global::RayBench.Queries++;
                long x = FloorCell(ray.ox), z = FloorCell(ray.oz);
                int stepX = Math.Sign(ray.dx), stepZ = Math.Sign(ray.dz);
                long dx = Math.Abs(ray.dx), dz = Math.Abs(ray.dz);
                long nextX = stepX > 0 ? (x + 1) * BenchCellMm - ray.ox : ray.ox - x * BenchCellMm;
                long nextZ = stepZ > 0 ? (z + 1) * BenchCellMm - ray.oz : ray.oz - z * BenchCellMm;
                while (true)
                {
                    if (global::RayBench.Counts) global::RayBench.Cells++;
                    index.CollectRayCell(false, (int)x, (int)z, benchCell);
                    foreach (uint key in benchCell)
                    {
                        int blocker = (int)key - 1;
                        if (benchSeen[blocker] == stamp) continue;
                        benchSeen[blocker] = stamp;
                        if (global::RayBench.Counts) global::RayBench.Gathered++;
                        if (tracker.TryGet(blocker, out var unit) &&
                            BenchTestBody(id, target, point, building, ray, unit)) return true;
                    }
                    if (dx == 0 && dz == 0) return false;
                    if (dz == 0 || dx != 0 && nextX * dz < nextZ * dx)
                    {
                        if (nextX * SimFixed.OneQ30 > ray.maxDistMm * dx) return false;
                        x += stepX;
                        nextX += BenchCellMm;
                    }
                    else
                    {
                        if (nextZ * SimFixed.OneQ30 > ray.maxDistMm * dz) return false;
                        z += stepZ;
                        nextZ += BenchCellMm;
                    }
                }
            }

            bool BenchWalkBodyCells(int id, int target, WeaponPoint point, uint building, SimShot ray,
                long minX, long maxX, long minZ, long maxZ, bool gather)
            {
                nativePositions.Rebuild();
                var index = nativePositions.BenchBlockers;
                // Crucible Small's bodies fit in the local grid. Fail loudly if the
                // benchmark fixture introduces a collider requiring regional coverage.
                if (index.HasRegionalOnly) throw new InvalidOperationException("Regional-only benchmark body.");
                benchSeen ??= new int[maxUnits];
                int stamp = ++benchStamp;
                if (global::RayBench.Counts) global::RayBench.Queries++;

                // Visit the grid slabs along the dominant axis from muzzle to target.
                // Within a slab, test the contiguous span of intersecting cells.
                bool majorX = Math.Abs(ray.dx) >= Math.Abs(ray.dz);
                long from = majorX ? ray.ox : ray.oz;
                long otherFrom = majorX ? ray.oz : ray.ox;
                long near = majorX ? minX : minZ;
                long far = majorX ? maxX : maxZ;
                long low = majorX ? minZ : minX;
                long high = majorX ? maxZ : maxX;
                int step = (majorX ? ray.dx : ray.dz) < 0 ? -1 : 1;
                long first = FloorCell(Math.Min(from, near));
                long last = FloorCell(Math.Max(from, far));
                long start = step > 0 ? first : last;
                long end = step > 0 ? last : first;
                for (long cell = start; ; cell += step)
                {
                    long slabMin = cell * BenchCellMm, slabMax = slabMin + BenchCellMm;
                    double a = double.PositiveInfinity, b = double.NegativeInfinity;
                    Include(near, low, slabMin, slabMax, ref a, ref b);
                    Include(near, high, slabMin, slabMax, ref a, ref b);
                    Include(far, low, slabMin, slabMax, ref a, ref b);
                    Include(far, high, slabMin, slabMax, ref a, ref b);
                    if (near <= slabMax && far >= slabMin)
                    {
                        a = Math.Min(a, low);
                        b = Math.Max(b, high);
                    }
                    if (a <= b)
                    {
                        long outerBegin = FloorCell((long)Math.Floor(a - 0.001d));
                        long outerEnd = FloorCell((long)Math.Ceiling(b + 0.001d));
                        for (long cross = outerBegin; cross <= outerEnd; cross++)
                        {
                            if (global::RayBench.Counts) global::RayBench.Cells++;
                            index.CollectRayCell(false, (int)(majorX ? cell : cross), (int)(majorX ? cross : cell), benchCell);
                            foreach (uint key in benchCell)
                            {
                                int blocker = (int)key - 1;
                                if (benchSeen[blocker] == stamp) continue;
                                benchSeen[blocker] = stamp;
                                if (global::RayBench.Counts) global::RayBench.Gathered++;
                                if (gather) benchGathered.Add(blocker);
                                else if (tracker.TryGet(blocker, out var unit) &&
                                    BenchTestBody(id, target, point, building, ray, unit)) return true;
                            }
                        }
                    }
                    if (cell == end) break;
                }
                return false;

                void Include(long to, long otherTo, long slabMin, long slabMax, ref double a, ref double b)
                {
                    long lo = Math.Max(Math.Min(from, to), slabMin);
                    long hi = Math.Min(Math.Max(from, to), slabMax);
                    if (lo > hi) return;
                    if (to == from)
                    {
                        a = Math.Min(a, Math.Min(otherFrom, otherTo));
                        b = Math.Max(b, Math.Max(otherFrom, otherTo));
                        return;
                    }
                    double slope = (double)(otherTo - otherFrom) / (to - from);
                    double atLo = otherFrom + slope * (lo - from);
                    double atHi = otherFrom + slope * (hi - from);
                    a = Math.Min(a, Math.Min(atLo, atHi));
                    b = Math.Max(b, Math.Max(atLo, atHi));
                }
            }

            static long FloorCell(long mm) => mm < 0 ? (mm + 1) / BenchCellMm - 1 : mm / BenchCellMm;
        }
    }
}

