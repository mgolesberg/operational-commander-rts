using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            internal int PrimarySlot(int id)
            {
                for (int s = 0; s < MaxSlots; s++)
                    if (SlotLive(id, s) || (!WeaponBroken(id, s) && airWorld.indirectWeapons?.Ammo(id, s) > 0))
                        return s;
                return -1;
            }

            bool MayTurnHull(int id, int slot) => slot == PrimarySlot(id) &&
                (orders[id].order == UnitOrder.Chase || orders[id].order == UnitOrder.AttackMove ||
                 orders[id].order == UnitOrder.AttackGround);

            bool ClearSample(int id, int slot, int target, TrackedUnit shooter, WeaponPoint muzzle,
                WeaponPoint point, bool hull, uint targetBuilding = 0) =>
                ClearSample(id, slot, target, shooter, muzzle, point, hull, out _, targetBuilding);

            bool ClearSample(int id, int slot, int target, TrackedUnit shooter, WeaponPoint muzzle,
                WeaponPoint point, bool hull, out bool obscured, uint targetBuilding = 0)
            {
                bool gathered = false;
                return ClearSample(id, slot, target, shooter, muzzle, point, hull, out obscured,
                    targetBuilding, default, ref gathered);
            }

            bool ClearSample(int id, int slot, int target, TrackedUnit shooter, WeaponPoint muzzle,
                WeaponPoint point, bool hull, out bool obscured, uint targetBuilding,
                ReadOnlySpan<WeaponPoint> upperAims, ref bool gathered)
            {
                obscured = false;
                int i = id * MaxSlots + slot;
                var mount = directMounts[i];
                long dx = point.X - muzzle.X, dy = point.Y - muzzle.Y, dz = point.Z - muzzle.Z;
                double horizontal = Math.Sqrt((double)dx * dx + (double)dz * dz);
                double length = Math.Sqrt(horizontal * horizontal + (double)dy * dy);
                if (length > mount.RangeMm * 1000d) return false;
                if (length < 1000d) return true;
                if (mount.HasPitchLimit)
                {
                    long angle = SimBallistics.Atan2Udeg(dy, (long)horizontal);
                    if (angle < mount.MinPitch - AimEpsilonUdeg || angle > mount.MaxPitch + AimEpsilonUdeg)
                        return false;
                }
                if (!hull)
                {
                    long arc = mount.YawRate > 0 ? mount.HalfArc : 0;
                    long bearing = SimBallistics.Atan2Udeg(dx, dz);
                    if (Math.Abs(WrapAngle(bearing - WeaponHeading(shooter) - mount.Offset)) > arc + AimEpsilonUdeg)
                        return false;
                }
                var ray = ClearanceRay(muzzle, point, length);
                obscured = true;
                if (nativeShotTerrain != null)
                {
                    if (nativeShotTerrain.ClipShotMm(ray, ray.maxDistMm, terrain.Width * 100, terrain.Height * 100)
                        < ray.maxDistMm) return false;
                }
                else if (terrain.RayTerrain(muzzle.X / 1000000f, muzzle.Y / 1000000f, muzzle.Z / 1000000f,
                    (float)(dx / length), (float)(dy / length), (float)(dz / length), (float)(length / 1000000d),
                    out float distance) && distance * 1000 < ray.maxDistMm) return false;

                if (airWorld.buildingRayBoxes != null)
                {
                    foreach (var building in airWorld.buildingRayBoxes.Values)
                    {
                        if (building.Id == targetBuilding) continue;
                        int pad = FriendlyBuilding(id, building.Id) ? 500 : 0;
                        if (pad == 0 && (building.Flags & SurfaceFlags.BlocksRays) == 0 &&
                            !airWorld.buildingHealth.ContainsKey(building.Id)) continue;
                        var box = BuildingBody(building, pad);
                        long ground = box.baseY;
                        long hit = SimDirectResolve.RayBodyT(ray, box, ground);
                        if (hit >= 0 && hit < ray.maxDistMm && !(targetBuilding == 0 && target == -1 && pad == 0 && ContainsAimPoint(box, ground, point)))
                            return false;
                    }
                }
                if (UnitBlocksSample(id, target, targetBuilding, muzzle, point, ray, upperAims, ref gathered))
                    return false;
                obscured = false;
                return true;
            }

            bool FriendlyBuilding(int shooter, uint id) =>
                airWorld.buildingHealth.TryGetValue(id, out var state) && state.Side == side[shooter];

            bool EnemyBuilding(int shooter, uint id) =>
                airWorld.buildingHealth.TryGetValue(id, out var state) && state.Side >= 0 && state.Side != side[shooter];

            internal const int BuildingAim = -2;

            static long BuildingTarget(uint id) => -(long)id - 1;

            static SimBody BuildingBody(Occluder building, int pad = 0) => new SimBody
            {
                x = ((long)building.Min.X + building.Max.X) * 5,
                z = ((long)building.Min.Y + building.Max.Y) * 5,
                hw = ((long)building.Max.X - building.Min.X) * 5 + pad,
                hl = ((long)building.Max.Y - building.Min.Y) * 5 + pad,
                baseY = building.Min.Z * 10L - pad,
                topY = ((long)building.Max.Z - building.Min.Z) * 10 + 2 * pad
            };

            bool AimAtBuilding(int id, int slot, TrackedUnit shooter, Occluder building,
                WeaponPoint muzzle, bool hull, out WeaponPoint aim)
            {
                var box = BuildingBody(building);
                long y = box.baseY + box.topY / 2;
                aim = new WeaponPoint(box.x * 1000, y * 1000, box.z * 1000);
                if (ClearSample(id, slot, -1, shooter, muzzle, aim, hull, out bool obscured, building.Id)) return true;
                if (!obscured) return false;
                Span<PointCm> points = stackalloc PointCm[9];
                var local = new PointCm((int)((muzzle.X / 1000 - box.x) / 10),
                    (int)((muzzle.Z / 1000 - box.z) / 10), (int)((muzzle.Y / 1000 - y) / 10));
                ExplosionSilhouette.Sample(local, Math.Max(1, (int)(box.hw / 5)),
                    Math.Max(1, (int)(box.hl / 5)), Math.Max(1, (int)(box.topY / 10)), points);
                Span<int> upper = stackalloc int[3];
                UpperSamples(points, upper);
                Span<WeaponPoint> upperAims = stackalloc WeaponPoint[3];
                for (int rank = 0; rank < upper.Length; rank++)
                {
                    var p = points[upper[rank]];
                    // Pull surface samples slightly inside so the actual ray intersects the box.
                    upperAims[rank] = new WeaponPoint(box.x * 1000 + p.X * 9900L, y * 1000 + p.Z * 9900L,
                        box.z * 1000 + p.Y * 9900L);
                }
                bool gathered = false;
                foreach (var point in upperAims)
                {
                    aim = point;
                    if (ClearSample(id, slot, -1, shooter, muzzle, aim, hull, out _, building.Id, upperAims, ref gathered))
                        return true;
                }
                return false;
            }

            static void UpperSamples(ReadOnlySpan<PointCm> points, Span<int> upper)
            {
                // Z is height in the blast sampler. Break ties by sample index.
                int selected = 0;
                for (int rank = 0; rank < upper.Length; rank++)
                {
                    int highest = -1;
                    for (int i = 0; i < points.Length; i++)
                        if ((selected & (1 << i)) == 0 && (highest < 0 || points[i].Z > points[highest].Z))
                            highest = i;
                    upper[rank] = highest;
                    selected |= 1 << highest;
                }
            }

            static bool ContainsAimPoint(SimBody box, long ground, WeaponPoint p)
            {
                var point = new SimShot { ox = p.X / 1000, oy = p.Y / 1000, oz = p.Z / 1000 };
                return SimDirectResolve.RayBodyT(point, box, ground) == 0;
            }

            readonly List<SurfacePatch> clearancePatches = new List<SurfacePatch>();
            static readonly int[] RidgeSections = { 64, 32, 96, 16, 112, 8, 120, 4, 124, 2, 126, 1, 127, 48, 80 };

            // A base-mesh section can prove that every aim point is covered.
            // A terrain patch overlapping the section can cut through the ridge.
            bool BehindRidge(WeaponPoint start, WeaponPoint end, int target)
            {
                var field = airWorld.BaseTerrain;
                if (nativeShotTerrain == null || field == null ||
                    Math.Max(Math.Abs(start.X - end.X), Math.Abs(start.Z - end.Z)) < 200000000L) return false;
                const int cell = Heightfield.SampleCm;
                int radius = IsExteriorRider(target) ? 110 :
                    (int)((hitboxHalfWidthMm[target] + hitboxHalfLengthMm[target]) / 10) + 10;
                int height = (int)(EffTopUm(target) / 10000) + 5;
                foreach (int section in RidgeSections)
                {
                    int x = (int)((start.X * (128 - section) + end.X * section) / 1280000);
                    int z = (int)((start.Z * (128 - section) + end.Z * section) / 1280000);
                    int top = (int)((start.Y * (128 - section) + end.Y * section) / 1280000) + height;
                    if (x - radius < 0 || z - radius < 0 || x + radius >= field.WidthCm ||
                        z + radius >= field.HeightCm) continue;
                    bool solid = true;
                    for (int row = (z - radius) / cell; solid && row <= (z + radius) / cell + 1; row++)
                        for (int col = (x - radius) / cell; col <= (x + radius) / cell + 1; col++)
                            if (field.VertexElevationCm(col, row) <= top) { solid = false; break; }
                    if (!solid) continue;
                    airWorld.ReadTerrainFeatures(new BoundsCm(x - radius, z - radius, x + radius, z + radius),
                        clearancePatches);
                    if (clearancePatches.Count == 0) return true;
                }
                return false;
            }

            bool AimAtUnit(int id, int slot, TrackedUnit shooter, TrackedUnit other,
                WeaponPoint muzzle, bool hull, out WeaponPoint aim, bool rememberSample = true)
            {
                int target = other.id;
                int index = id * MaxSlots + slot;
                var origin = WeaponPosition(target, other);
                long cy = origin.Y + EffTopUm(target) / 2;
                aim = new WeaponPoint(origin.X, cy, origin.Z);
                if (BehindRidge(muzzle, aim, target)) return false;
                if (ClearSample(id, slot, target, shooter, muzzle, aim, hull, out bool obscured))
                {
                    if (rememberSample) sampleIndex[index] = 0;
                    return true;
                }
                if (!obscured || (IsAircraftTarget(target) && !IsLanded(target))) return false;
                long dx = (muzzle.X - origin.X) / 10000, dz = (muzzle.Z - origin.Z) / 10000;
                SimDirectAim.SinCosFull(WeaponHeading(other), out long sin, out long cos);
                long q = SimFixed.OneQ30;
                var local = new PointCm((int)((dx * cos - dz * sin) / q), (int)((dx * sin + dz * cos) / q),
                    (int)((muzzle.Y - cy) / 10000));
                Span<PointCm> points = stackalloc PointCm[9];
                ExplosionSilhouette.Sample(local, IsExteriorRider(target) ? 100 : Math.Max(1, (int)(hitboxHalfWidthMm[target] / 5)),
                    IsExteriorRider(target) ? 100 : Math.Max(1, (int)(hitboxHalfLengthMm[target] / 5)),
                    Math.Max(1, (int)(EffTopUm(target) / 10000)), points);
                Span<int> upper = stackalloc int[3];
                UpperSamples(points, upper);
                int previous = mountTarget[index] == target + 1 ? sampleIndex[index] - 1 : -1;
                int preferred = upper.IndexOf(previous);
                if (preferred > 0) (upper[0], upper[preferred]) = (upper[preferred], upper[0]);
                Span<WeaponPoint> upperAims = stackalloc WeaponPoint[3];
                for (int rank = 0; rank < upper.Length; rank++)
                {
                    var p = points[upper[rank]];
                    upperAims[rank] = new WeaponPoint(origin.X + (p.X * cos + p.Y * sin) * 10000 / q,
                        cy + p.Z * 10000L, origin.Z + (p.Y * cos - p.X * sin) * 10000 / q);
                }
                bool gathered = false;
                for (int rank = 0; rank < upperAims.Length; rank++)
                {
                    aim = upperAims[rank];
                    if (ClearSample(id, slot, target, shooter, muzzle, aim, hull, out _, 0, upperAims, ref gathered))
                    {
                        if (rememberSample) sampleIndex[index] = (byte)(upper[rank] + 1);
                        return true;
                    }
                }
                return false;
            }

            bool RepositionForOrder(int id, ref TrackedUnit unit, int target, WeaponPoint aim, float dt, float now, float? flightAgl = null)
            {
                int slot = PrimarySlot(id);
                if (slot < 0 || !SlotLive(id, slot) || topSpeed[id] <= 0) return false;
                var muzzle = DirectMuzzle(id, unit, id * MaxSlots + slot);
                TrackedUnit other = default;
                if (target >= 0 && !tracker.TryGet(target, out other)) return false;
                bool Clear(TrackedUnit shooter, WeaponPoint start)
                {
                    using var timing = new TargetTiming(airWorld);
                    return target >= 0 ? AimAtUnit(id, slot, shooter, other, start, true, out _, rememberSample: false)
                        : ClearSample(id, slot, -1, shooter, start, aim, true);
                }
                if (Clear(unit, muzzle)) return false;
                float dx = aim.X / 1000000f - unit.x, dz = aim.Z / 1000000f - unit.z;
                float distance = MathF.Sqrt(dx * dx + dz * dz);
                if (distance < .01f) return false;
                ref var leg = ref clearanceLeg[id];
                if (leg.retry <= (long)airWorld.Tick || leg.target != target || leg.order != orders[id].order)
                {
                    leg = (target, orders[id].order, (long)airWorld.Tick + 10, false, 0, 0);
                    float sideX = dz / distance, sideZ = -dx / distance;
                    for (int step = 1; step <= 4 && !leg.valid; step++)
                    {
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            float offset = sign * 4 * step;
                            float x = unit.x + sideX * offset, z = unit.z + sideZ * offset;
                            if (x < 0 || z < 0 || x >= terrain.Width || z >= terrain.Height ||
                                !flightAgl.HasValue && !terrain.IsPassable((int)x, (int)z)) continue;
                            int rise = terrain.HeightAt((int)x, (int)z) - terrain.HeightAt((int)unit.x, (int)unit.z);
                            var start = new WeaponPoint(muzzle.X + UmRound(x - unit.x), muzzle.Y + rise * 1000000L,
                                muzzle.Z + UmRound(z - unit.z));
                            if (!Clear(unit, start)) continue;
                            leg.valid = true;
                            leg.x = x;
                            leg.z = z;
                            break;
                        }
                    }
                }
                if (!leg.valid)
                {
                    // No local sidestep clears the shot (e.g. a wide ridge):
                    // close toward the aim point instead of holding in place,
                    // so the unit crests traversable rises and regains line of
                    // sight. Air keeps station rather than flying blind at
                    // obstructions.
                    if (flightAgl.HasValue) return false;
                    Steer(id, ref unit, aim.X / 1000000f, aim.Z / 1000000f, dt, now, stoppingRadius: .25f);
                    return true;
                }
                if (flightAgl.HasValue)
                    AirTravel(id, ref unit, leg.x, leg.z, flightAgl.Value, topSpeed[id], dt, now);
                else
                    Steer(id, ref unit, leg.x, leg.z, dt, now, stoppingRadius: .25f);
                return true;
            }

            readonly (int target, UnitOrder order, long retry, bool valid, float x, float z)[] clearanceLeg;

            bool SelectDirect(int id, int s, TrackedUnit shooter, bool hull, out int target)
            {
                using var timing = new TargetTiming(airWorld);
                int i = id * MaxSlots + s;
                WeaponPoint? muzzle = null;
                WeaponPoint Muzzle() => muzzle ??= DirectMuzzle(id, shooter, i);
                long stored = mountTarget[i];
                target = stored > 0 ? (int)stored - 1 : -1;
                if (stored < -1)
                {
                    uint building = (uint)(-stored - 1);
                    if (EnemyBuilding(id, building) && airWorld.buildingRayBoxes.TryGetValue(building, out var box) &&
                        box.Min.Y / 100f <= maxTargetZ[id] && AimAtBuilding(id, s, shooter, box, Muzzle(), hull, out mountAim[i]))
                    {
                        target = BuildingAim;
                        return true;
                    }
                }
                if (target >= 0 && IsTargetCandidate(id, target, false) && tracker.TryGet(target, out var kept)
                    && kept.z <= maxTargetZ[id] && AimAtUnit(id, s, shooter, kept, Muzzle(), hull, out mountAim[i])) return true;
                int rejected = target;
                mountTarget[i] = 0;
                target = -1;
                int count = tracker.Query(shooter.x, shooter.z, SlotRange(id, s), queryBuf, maxUnits);
                candidates.Clear();
                long x = MmRound(shooter.x), y = MmRound(BaseY(id)), z = MmRound(shooter.z);
                for (int k = 0; k < count; k++)
                {
                    var other = tracker.Slot(queryBuf[k]);
                    if (other.id == rejected || other.z > maxTargetZ[id] || !IsTargetCandidate(id, other.id, false)) continue;
                    long distance = DistanceSquaredMm(other, x, y, z);
                    if (distance > directMounts[i].RangeMm * directMounts[i].RangeMm) continue;
                    candidates.Add((avoidInf[i] && domain[other.id] == DirectFireDomain.Infantry, distance, 0, (uint)other.id));
                }
                if (airWorld.buildingRayBoxes != null)
                    foreach (var building in airWorld.buildingRayBoxes.Values)
                    {
                        if (stored == BuildingTarget(building.Id) || !EnemyBuilding(id, building.Id) ||
                            building.Min.Y / 100f > maxTargetZ[id]) continue;
                        var box = BuildingBody(building);
                        long dx = box.x - x, dy = box.baseY - y, dz = box.z - z;
                        long distance = dx * dx + dy * dy + dz * dz;
                        if (distance <= directMounts[i].RangeMm * directMounts[i].RangeMm)
                            candidates.Add((false, distance, 1, building.Id));
                    }
                if (candidates.Count == 0) return false;
                var origin = Muzzle();
                int first = 0;
                for (int k = 1; k < candidates.Count; k++)
                    if (candidates[k].CompareTo(candidates[first]) < 0) first = k;
                if (TryDirectCandidate(id, s, shooter, origin, hull, candidates[first], out target)) return true;

                // Remove the failed minimum in constant time before sorting the tail.
                int last = candidates.Count - 1;
                candidates[first] = candidates[last];
                candidates.RemoveAt(last);
                candidates.Sort();
                foreach (var candidate in candidates)
                    if (TryDirectCandidate(id, s, shooter, origin, hull, candidate, out target)) return true;
                return false;
            }

            bool TryDirectCandidate(int id, int slot, TrackedUnit shooter, WeaponPoint muzzle, bool hull,
                (bool Infantry, long Distance, int Kind, uint Id) candidate, out int target)
            {
                int i = id * MaxSlots + slot;
                target = -1;
                if (candidate.Kind == 1)
                {
                    var building = airWorld.buildingRayBoxes[candidate.Id];
                    if (!AimAtBuilding(id, slot, shooter, building, muzzle, hull, out mountAim[i])) return false;
                    mountTarget[i] = BuildingTarget(candidate.Id);
                    target = BuildingAim;
                    return true;
                }
                if (!tracker.TryGet((int)candidate.Id, out var other) ||
                    !AimAtUnit(id, slot, shooter, other, muzzle, hull, out mountAim[i])) return false;
                target = (int)candidate.Id;
                mountTarget[i] = target + 1;
                return true;
            }

            readonly System.Collections.Generic.List<(bool Infantry, long Distance, int Kind, uint Id)> candidates =
                new System.Collections.Generic.List<(bool, long, int, uint)>();

            bool IsTargetCandidate(int shooter, int target, bool skipInfantry)
            {
                return target != shooter && IsAlive(target) && !IsInside(target)
                    && side[target] != side[shooter]
                    && (!skipInfantry || domain[target] != DirectFireDomain.Infantry)
                    && (observed == null || observed(shooter, target));
            }

            // Nearest enemy to self in the slot's range. avoidInfantry slots
            // run two passes: non-infantry first, everything if that finds
            // nothing (explicit orders bypass this and always override).
            public int Acquire(int id, float x, float z, int slot, float now)
            {
                var i = id * MaxSlots + slot;
                if (!SlotLive(id, slot))
                    return -1;
                if (!avoidInf[i])
                    return AcquirePass(id, x, z, directMounts[i].RangeMm, false);
                var best = AcquirePass(id, x, z, directMounts[i].RangeMm, true);
                if (best < 0)
                    best = AcquirePass(id, x, z, directMounts[i].RangeMm, false);
                return best;
            }

            internal bool IsAircraftTarget(int target) =>
                IsAir(target) || domain[target] == DirectFireDomain.Aircraft;

            internal int AcquirePropelledTarget(int id, float x, float z, long rangeMm, bool canTargetAir) =>
                AcquirePass(id, x, z, rangeMm, false, canTargetAir);

            internal int RetainPropelled(int id, TrackedUnit shooter, int slot, long range, bool allowAir)
            {
                using var timing = new TargetTiming(airWorld, propelled: true);
                int i = id * MaxSlots + slot;
                long stored = mountTarget[i];
                long x = MmRound(shooter.x), y = MmRound(BaseY(id)), z = MmRound(shooter.z);
                long limit = range * range;
                int target = stored > 0 ? (int)stored - 1 : -1;
                if (target >= 0 && IsTargetCandidate(id, target, false) && (allowAir || !IsAircraftTarget(target)) &&
                    tracker.TryGet(target, out var other) && other.z <= maxTargetZ[id] &&
                    DistanceSquaredMm(other, x, y, z) <= limit) return target;
                if (stored < -1 && EnemyBuilding(id, (uint)(-stored - 1)) &&
                    airWorld.buildingRayBoxes.TryGetValue((uint)(-stored - 1), out var kept) &&
                    InBuildingRange(id, kept, x, y, z, limit, out _))
                    return BuildingAim;

                target = AcquirePropelledTarget(id, shooter.x, shooter.z, range, allowAir);
                long best = target >= 0 && tracker.TryGet(target, out var bestUnit)
                    ? DistanceSquaredMm(bestUnit, x, y, z) : long.MaxValue;
                uint buildingId = 0;
                if (airWorld.buildingRayBoxes != null)
                    foreach (var building in airWorld.buildingRayBoxes.Values)
                    {
                        if (!EnemyBuilding(id, building.Id) ||
                            !InBuildingRange(id, building, x, y, z, limit, out long distance) ||
                            distance > best || distance == best && (buildingId == 0 || building.Id >= buildingId))
                            continue;
                        best = distance;
                        buildingId = building.Id;
                    }
                if (buildingId == 0)
                {
                    mountTarget[i] = target + 1;
                    return target;
                }
                mountTarget[i] = BuildingTarget(buildingId);
                var box = BuildingBody(airWorld.buildingRayBoxes[buildingId]);
                mountAim[i] = new WeaponPoint(box.x * 1000, (box.baseY + box.topY / 2) * 1000, box.z * 1000);
                return BuildingAim;
            }

            bool InBuildingRange(int shooter, Occluder building, long x, long y, long z, long limit, out long squared)
            {
                var box = BuildingBody(building);
                long dx = box.x - x, dy = box.baseY - y, dz = box.z - z;
                squared = dx * dx + dy * dy + dz * dz;
                return squared <= limit && box.z <= maxTargetZ[shooter] * 1000;
            }

            internal bool TryReadPropelledAim(int id, int slot, out IndirectPointMm point, out int target)
            {
                long stored = mountTarget[id * MaxSlots + slot];
                target = stored > 0 ? (int)stored - 1 : -1;
                point = stored < -1 ? PropelledBuildingPoint(id, slot) : default;
                return stored < -1 || IsAlive(target);
            }

            internal IndirectPointMm PropelledBuildingPoint(int id, int slot)
            {
                var aim = mountAim[id * MaxSlots + slot];
                return new IndirectPointMm(aim.X / 1000, aim.Z / 1000);
            }

            int AcquirePass(int id, float x, float z, long rangeMm, bool skipInfantry,
                bool canTargetAir = true)
            {
                var found = tracker.Query(x, z, rangeMm / 1000f, queryBuf, maxUnits);
                long originX = MmRound(x), originY = MmRound(BaseY(id)), originZ = MmRound(z);
                var best = -1;
                long bestD2 = long.MaxValue;
                float ceiling = maxTargetZ[id];
                for (var k = 0; k < found; k++)
                {
                    var u = tracker.Slot(queryBuf[k]);
                    if (u.z > ceiling || !canTargetAir && IsAircraftTarget(u.id))
                        continue;
                    if (!IsTargetCandidate(id, u.id, skipInfantry))
                        continue;
                    long d2 = DistanceSquaredMm(u, originX, originY, originZ);
                    if (d2 <= rangeMm * rangeMm && d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = u.id;
                    }
                }
                return best;
            }

            long DistanceSquaredMm(TrackedUnit unit, long x, long y, long z)
            {
                var position = WeaponPosition(unit.id, unit);
                long dx = position.X / 1000 - x, dy = position.Y / 1000 - y, dz = position.Z / 1000 - z;
                return dx * dx + dy * dy + dz * dz;
            }

            // Commander query: picks the victim minimizing
            // estimated time-to-kill (damage-only: hit chance assumed 1).
            // Folds flank (via WouldFlank) and elevation (via grounds) into
            // the estimate. Roughly 10-20x Acquire per candidate (atan2 plus
            // memory scan dominate); use sparingly (commander-level picks).
            public int QuickestKill(int id, float x, float z, int slot, float now)
            {
                var i = id * MaxSlots + slot;
                if (!SlotLive(id, slot))
                    return -1;
                if (!avoidInf[i])
                    return QuickestPass(id, x, z, directMounts[i].RangeMm, now, false);
                var best = QuickestPass(id, x, z, directMounts[i].RangeMm, now, true);
                if (best < 0)
                    best = QuickestPass(id, x, z, directMounts[i].RangeMm, now, false);
                return best;
            }

            int QuickestPass(int id, float x, float z, long rangeMm, float now,
                bool skipInfantry)
            {
                var found = tracker.Query(x, z, rangeMm / 1000f, queryBuf, maxUnits);
                long originX = MmRound(x), originY = MmRound(BaseY(id)), originZ = MmRound(z);
                var best = -1;
                long bestMultiplier = 0;
                float ceiling = maxTargetZ[id];
                for (var k = 0; k < found; k++)
                {
                    var u = tracker.Slot(queryBuf[k]);
                    if (u.z > ceiling)
                        continue;
                    var tid = u.id;
                    if (!IsTargetCandidate(id, tid, skipInfantry))
                        continue;
                    if (DistanceSquaredMm(u, originX, originY, originZ) > rangeMm * rangeMm)
                        continue;
                    long mult = EstimateMultiplierQ(id, originX, originZ, u, now);
                    // The same mount's base damage and period cancel when ranking targets.
                    if (mult > 0 && (best < 0 || hp[tid] * bestMultiplier < hp[best] * mult))
                    {
                        bestMultiplier = mult;
                        best = tid;
                    }
                }
                return best;
            }

            long EstimateMultiplierQ(int id, long x, long z, TrackedUnit u, float now)
            {
                int tid = u.id;
                var target = WeaponPosition(tid, u);
                long sx = x * 1000 - target.X, sz = z * 1000 - target.Z;
                long shooterHeight = nativePositions != null ? nativePositions.Center(id).Z * 10000L : UmRound(BaseY(id));
                long nowUs = (long)Math.Round(now * 1000000d);
                long mult = SimDirectFire.SimElevationPerMille(shooterHeight, target.Y,
                    combatMemory.IsCrested(id, nowUs), combatMemory.IsCrested(tid, nowUs)) * SimFixed.OneQ30 / 1000;
                if (hasArmor[tid])
                {
                    SimDirectAim.SinCosFull(WrapAngle(WeaponHeading(u)), out long sin, out long cos);
                    if (SimDirectFire.SimIsFrontal(sx, sz, sin, cos))
                        mult = mult * (SimFixed.OneQ30 - (armorMinQ[tid] + armorMaxQ[tid]) / 2) / SimFixed.OneQ30;
                }
                if (combatMemory.WouldFlank(tid, nowUs / 1000L, sx, sz))
                    mult = mult * 3 / 2;
                return mult;
            }
        }
    }
}
