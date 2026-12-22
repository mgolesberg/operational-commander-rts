using System;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        public partial class GameplayUnits
        {
            bool IsTargetCandidate(int shooter, int target, bool skipInfantry)
            {
                return target != shooter && IsAlive(target) && !IsInside(target)
                    && side[target] != side[shooter]
                    && (!skipInfantry || domain[target] != DirectFireDomain.Infantry)
                    && (observed == null || observed(shooter, target));
            }

            bool AnyEnemyInRange(int id, float x, float z, float r)
            {
                var found = tracker.Query(x, z, r, queryBuf, maxUnits);
                long originX = MmRound(x), originZ = MmRound(z), rangeMm = MmRound(r);
                for (var k = 0; k < found; k++)
                {
                    var u = tracker.Slot(queryBuf[k]);
                    if (!IsTargetCandidate(id, u.id, false))
                        continue;
                    if (DistanceSquaredMm(u, originX, originZ) <= rangeMm * rangeMm)
                        return true;
                }
                return false;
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

            internal int AcquirePass(int id, float x, float z, long rangeMm, bool skipInfantry)
            {
                var found = tracker.Query(x, z, rangeMm / 1000f, queryBuf, maxUnits);
                long originX = MmRound(x), originZ = MmRound(z);
                var best = -1;
                long bestD2 = long.MaxValue;
                float ceiling = maxTargetZ[id];
                for (var k = 0; k < found; k++)
                {
                    var u = tracker.Slot(queryBuf[k]);
                    if (u.z > ceiling)
                        continue;
                    if (!IsTargetCandidate(id, u.id, skipInfantry))
                        continue;
                    long d2 = DistanceSquaredMm(u, originX, originZ);
                    if (d2 <= rangeMm * rangeMm && d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = u.id;
                    }
                }
                return best;
            }

            long DistanceSquaredMm(TrackedUnit unit, long x, long z)
            {
                var position = WeaponPosition(unit.id, unit);
                long dx = position.X / 1000 - x, dz = position.Z / 1000 - z;
                return dx * dx + dz * dz;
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
                long originX = MmRound(x), originZ = MmRound(z);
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
                    if (DistanceSquaredMm(u, originX, originZ) > rangeMm * rangeMm)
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
