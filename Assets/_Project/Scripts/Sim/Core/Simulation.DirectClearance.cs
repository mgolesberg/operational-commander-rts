using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            const int ClearanceCellMm = 10000;
            readonly List<uint> clearanceCell = new List<uint>();
            readonly List<int> upperBlockers = new List<int>();
            readonly uint[] clearanceSeen;
            uint clearanceStamp;

            static SimShot ClearanceRay(WeaponPoint muzzle, WeaponPoint point, double lengthUm)
            {
                var ray = new SimShot
                {
                    ox = muzzle.X / 1000, oy = muzzle.Y / 1000, oz = muzzle.Z / 1000,
                    maxDistMm = (long)(lengthUm / 1000d)
                };
                SimDirectAim.AimDirectionQ30(muzzle.X, muzzle.Y, muzzle.Z, point.X, point.Y, point.Z,
                    out ray.dx, out ray.dy, out ray.dz);
                return ray;
            }

            bool UnitBlocksSample(int id, int target, uint building, WeaponPoint muzzle, WeaponPoint point,
                SimShot ray, ReadOnlySpan<WeaponPoint> upperAims, ref bool gathered)
            {
                var positions = airWorld.gameplayTracker;
                var index = positions.ClearanceIndex;
                if (upperAims.IsEmpty)
                {
                    positions.Rebuild();
                    StartClearanceVisit();
                    return WalkClearanceRay(index, false, id, target, building, point, ray) ||
                        index.HasRegionalOnly && WalkClearanceRay(index, true, id, target, building, point, ray);
                }

                if (!gathered)
                {
                    positions.Rebuild();
                    StartClearanceVisit();
                    upperBlockers.Clear();
                    var corridor = new UpperRayCorridor(muzzle, upperAims);
                    GatherUpperBlockers(index, false, corridor);
                    if (index.HasRegionalOnly) GatherUpperBlockers(index, true, corridor);
                    gathered = true;
                }
                foreach (int blocker in upperBlockers)
                    if (BlocksSample(blocker, id, target, building, point, ray)) return true;
                return false;
            }

            void StartClearanceVisit()
            {
                if (++clearanceStamp != 0) return;
                Array.Clear(clearanceSeen, 0, clearanceSeen.Length);
                clearanceStamp = 1;
            }

            bool VisitClearanceBody(uint key, bool regional, SpatialIndex index, out int blocker)
            {
                blocker = (int)(key - 1);
                if (clearanceSeen[blocker] == clearanceStamp || regional && !index.IsRegionalOnly(key)) return false;
                clearanceSeen[blocker] = clearanceStamp;
                return true;
            }

            bool WalkClearanceRay(SpatialIndex index, bool regional, int id, int target, uint building,
                WeaponPoint point, SimShot ray)
            {
                int cell = regional ? Heightfield.TileCm * 10 : ClearanceCellMm;
                int x = CellAt(ray.ox, cell), z = CellAt(ray.oz, cell);
                int stepX = Math.Sign(ray.dx), stepZ = Math.Sign(ray.dz);
                long dx = Math.Abs(ray.dx), dz = Math.Abs(ray.dz);
                long nextX = stepX > 0 ? ((long)x + 1) * cell - ray.ox : ray.ox - (long)x * cell;
                long nextZ = stepZ > 0 ? ((long)z + 1) * cell - ray.oz : ray.oz - (long)z * cell;
                while (true)
                {
                    index.CollectRayCell(regional, x, z, clearanceCell);
                    foreach (uint key in clearanceCell)
                        if (VisitClearanceBody(key, regional, index, out int blocker) &&
                            BlocksSample(blocker, id, target, building, point, ray)) return true;

                    if (dx == 0 && dz == 0) return false;
                    // The index puts each padded body in every touched cell.
                    if (dz == 0 || dx != 0 && CompareClearanceProducts(nextX, dz, nextZ, dx) < 0)
                    {
                        if (CompareClearanceProducts(nextX, SimFixed.OneQ30, ray.maxDistMm, dx) > 0) return false;
                        x += stepX;
                        nextX += cell;
                    }
                    else
                    {
                        if (CompareClearanceProducts(nextZ, SimFixed.OneQ30, ray.maxDistMm, dz) > 0) return false;
                        z += stepZ;
                        nextZ += cell;
                    }
                }
            }

            static int CompareClearanceProducts(long a, long b, long c, long d)
            {
                const long fastLimit = long.MaxValue / SimFixed.OneQ30;
                return a <= fastLimit && c <= fastLimit
                    ? (a * b).CompareTo(c * d)
                    : ((decimal)a * b).CompareTo((decimal)c * d);
            }

            static int CellAt(long mm, int size) => (int)(mm < 0 ? (mm + 1) / size - 1 : mm / size);

            bool BlocksSample(int blocker, int id, int target, uint building, WeaponPoint point, SimShot ray)
            {
                if (blocker == id || blocker == target || IsInside(blocker) || !IsAlive(blocker) ||
                    !tracker.TryGet(blocker, out var unit)) return false;
                var pos = WeaponPosition(blocker, unit);
                int pad = side[blocker] == side[id] ? 500 : 0;
                bool rider = IsExteriorRider(blocker);
                var box = new SimBody
                {
                    x = pos.X / 1000, z = pos.Z / 1000,
                    hw = (rider ? 500 : hitboxHalfWidthMm[blocker]) + pad,
                    hl = (rider ? 500 : hitboxHalfLengthMm[blocker]) + pad,
                    topY = EffTopUm(blocker) / 1000 + 2 * pad
                };
                SimDirectAim.SinCosFull(WeaponHeading(unit), out box.yawSinQ30, out box.yawCosQ30);
                long hit = SimDirectResolve.RayBodyT(ray, box, pos.Y / 1000 - pad);
                if (hit < 0 || hit >= ray.maxDistMm) return false;
                return target != -1 || building != 0 || pad != 0 || !ContainsAimPoint(box, pos.Y / 1000, point);
            }

            void GatherUpperBlockers(SpatialIndex index, bool regional, UpperRayCorridor corridor)
            {
                int cell = regional ? Heightfield.TileCm * 10 : ClearanceCellMm;
                int first = CellAt(Math.Min(corridor.Origin, corridor.Near), cell);
                int last = CellAt(Math.Max(corridor.Origin, corridor.Far), cell);
                for (int along = first; along <= last; along++)
                {
                    long start = (long)along * cell;
                    corridor.Crossings(start, start + cell, out double low, out double high);
                    int from = CellAt((long)Math.Floor(low), cell);
                    int to = CellAt((long)Math.Ceiling(high), cell);
                    for (int across = from; across <= to; across++)
                    {
                        index.CollectRayCell(regional, corridor.MajorX ? along : across,
                            corridor.MajorX ? across : along, clearanceCell);
                        foreach (uint key in clearanceCell)
                            if (VisitClearanceBody(key, regional, index, out int blocker)) upperBlockers.Add(blocker);
                    }
                }
            }

            readonly struct UpperRayCorridor
            {
                internal readonly bool MajorX;
                internal readonly long Origin, Near, Far;
                readonly long across, low, high;

                internal UpperRayCorridor(WeaponPoint muzzle, ReadOnlySpan<WeaponPoint> aims)
                {
                    long x = muzzle.X / 1000, z = muzzle.Z / 1000;
                    long minX = long.MaxValue, minZ = long.MaxValue;
                    long maxX = long.MinValue, maxZ = long.MinValue;
                    foreach (var point in aims)
                    {
                        double dx = point.X - muzzle.X, dy = point.Y - muzzle.Y, dz = point.Z - muzzle.Z;
                        double horizontal = Math.Sqrt(dx * dx + dz * dz);
                        var ray = ClearanceRay(muzzle, point, Math.Sqrt(horizontal * horizontal + dy * dy));
                        double endX = x + ray.maxDistMm * (ray.dx / (double)SimFixed.OneQ30);
                        double endZ = z + ray.maxDistMm * (ray.dz / (double)SimFixed.OneQ30);
                        minX = Math.Min(minX, (long)Math.Floor(endX) - 1);
                        minZ = Math.Min(minZ, (long)Math.Floor(endZ) - 1);
                        maxX = Math.Max(maxX, (long)Math.Ceiling(endX) + 1);
                        maxZ = Math.Max(maxZ, (long)Math.Ceiling(endZ) + 1);
                    }
                    // The convex envelope of the muzzle and endpoint rectangle
                    // contains every upper segment, including endpoint rounding.
                    MajorX = Math.Max(Math.Abs(minX - x), Math.Abs(maxX - x)) >=
                        Math.Max(Math.Abs(minZ - z), Math.Abs(maxZ - z));
                    Origin = MajorX ? x : z;
                    across = MajorX ? z : x;
                    Near = MajorX ? minX : minZ;
                    Far = MajorX ? maxX : maxZ;
                    low = MajorX ? minZ : minX;
                    high = MajorX ? maxZ : maxX;
                }

                internal void Crossings(long start, long end, out double min, out double max)
                {
                    min = double.PositiveInfinity;
                    max = double.NegativeInfinity;
                    if (Near <= end && Far >= start)
                    {
                        min = low;
                        max = high;
                    }
                    IncludeEdge(Near, low, start, end, ref min, ref max);
                    IncludeEdge(Near, high, start, end, ref min, ref max);
                    IncludeEdge(Far, low, start, end, ref min, ref max);
                    IncludeEdge(Far, high, start, end, ref min, ref max);
                }

                void IncludeEdge(long to, long cross, long start, long end, ref double min, ref double max)
                {
                    long lo = Math.Max(Math.Min(Origin, to), start);
                    long hi = Math.Min(Math.Max(Origin, to), end);
                    if (lo > hi) return;
                    if (to == Origin)
                    {
                        min = Math.Min(min, Math.Min(across, cross));
                        max = Math.Max(max, Math.Max(across, cross));
                        return;
                    }
                    double slope = (double)(cross - across) / (to - Origin);
                    double a = across + slope * (lo - Origin), b = across + slope * (hi - Origin);
                    min = Math.Min(min, Math.Min(a, b));
                    max = Math.Max(max, Math.Max(a, b));
                }
            }
        }
    }
}

