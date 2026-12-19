using System;
using System.IO;

namespace Sim.Core
{
    // Fixed-point direct-fire decision core (ADR-001 Q1): the per-hit
    // math of DirectFire.FinishShot plus the aim helpers it needs, in
    // milli-HP, micrometers, microdegrees, and Q30. Ray traversal lives
    // in SimDirectResolve, with terrain clipping at shot dispatch. This file
    // owns only what a resolved hit decides: damage roll, elevation,
    // armor, frontal arc, flank memory, turret traverse,
    // bearings.
    public struct SimHit
    {
        public int BodyIndex;
        public int DamageMhp;
        public long DamageRollQ30;
        public long DistanceUm;
    }

    public static class SimDirectFire
    {
        // Frontal arc is +-60 degrees off the facing: a hit counts as
        // frontal when the normalized victim->muzzle dot exceeds cos(60),
        // compared without any square root: 2*dot > len, all integer.
        // The 1 mm minimum matches the float lenSq < 1e-6 m^2 gate.
        public static bool SimIsFrontal(long sxUm, long szUm, long fxQ30, long fzQ30)
        {
            long sxmm = sxUm / 1000;
            long szmm = szUm / 1000;
            long lenSq = checked(sxmm * sxmm + szmm * szmm);
            if (lenSq < 1)
                return false;
            long dotQ = checked(sxmm * fxQ30 + szmm * fzQ30);
            if (dotQ <= 0)
                return false;
            long lenmm = (long)SimBallistics.ISqrt((ulong)lenSq);
            return (dotQ << 1) > lenmm * SimFixed.OneQ30;
        }

        // Elevation multiplier in per-mille (1250/750/1000): exact integer
        // threshold comparison on ground heights, crest flags included.
        public static int SimElevationPerMille(long shooterUm, long targetUm,
            bool shooterCrested, bool targetCrested)
        {
            long dh = shooterUm - targetUm;
            if (dh >= 2000000L)
                return shooterCrested ? 1000 : 1250;
            if (dh <= -2000000L)
                return targetCrested ? 1000 : 750;
            return 1000;
        }

        public static long WrapUdeg(long a)
        {
            while (a > 180000000L)
                a -= 360000000L;
            while (a <= -180000000L)
                a += 360000000L;
            return a;
        }

        public static SimHit FinishShotMhp(int bodyIndex, long distanceUm,
            int baseDamageMhp, long rollQ30, int resistanceMhp, int elevPerMille,
            int directArmorMhp, long minRedQ30, long maxRedQ30,
            long sxUm, long szUm, long fxQ30, long fzQ30, int flankPerMille,
            ref SimXorShift rng)
        {
            SimHit hit = new SimHit();
            hit.BodyIndex = bodyIndex;
            hit.DamageRollQ30 = rollQ30;
            hit.DistanceUm = distanceUm;
            if (bodyIndex < 0)
            {
                hit.DamageMhp = 0;
                return hit;
            }
            // Half-up rounding on every narrowing step: plain truncation
            // biases damage down ~0.5 mhp per shot, which twin HP tracks
            // accumulate into visible drift over a firefight.
            long d = RollDamageMhp(baseDamageMhp, rollQ30);
            d = Math.Max(0L, d - directArmorMhp - resistanceMhp);
            d = (d * elevPerMille * flankPerMille + 500000L) / 1000000L;
            if ((minRedQ30 > 0 || maxRedQ30 > 0) &&
                SimIsFrontal(sxUm, szUm, fxQ30, fzQ30))
            {
                long span = maxRedQ30 - minRedQ30;
                long reduction = minRedQ30;
                if (span > 0)
                    reduction += (span * rng.NextQ30()) >> 30;
                d = (d * (SimFixed.OneQ30 - reduction) + (1L << 29)) >> 30;
            }
            hit.DamageMhp = (int)Math.Min(int.MaxValue, d);
            return hit;
        }

        internal static long RollDamageMhp(int baseDamageMhp, long rollQ30) =>
            (baseDamageMhp * ((SimFixed.OneQ30 >> 1) + rollQ30) + (1L << 29)) >> 30;

        // Turret traverse and elevation integrator, mirroring AimTurret:
        // clamp-then-slew the turret toward the desired bearing at the
        // traverse rate, clamp-then-slew the pitch at the elevation rate,
        // aligned when both sit inside their epsilons. Angles are
        // microdegrees, time is milliseconds.
        public static bool AimTurretUdeg(long hullYawUdeg, long mountDirUdeg,
            long halfUdeg, long travRateUdegPerSec, ref long turretYawUdeg,
            long dxUm, long dzUm, long dtMs, bool limitElevation,
            long minElevUdeg, long maxElevUdeg, long elevRateUdegPerSec,
            long targetYUm, long muzzleYUm, ref long pitchUdeg, long aimEpsilonUdeg)
            => AimTurretStepUdeg(hullYawUdeg, mountDirUdeg, halfUdeg,
                travRateUdegPerSec <= 0 ? -1 : travRateUdegPerSec * dtMs / 1000,
                ref turretYawUdeg, dxUm, dzUm, limitElevation,
                minElevUdeg, maxElevUdeg, Math.Max(0, elevRateUdegPerSec) * dtMs / 1000,
                targetYUm - muzzleYUm, ref pitchUdeg, aimEpsilonUdeg);

        internal static bool AimTurretStepUdeg(long hullYawUdeg, long mountDirUdeg, long halfUdeg,
            long yawStep, ref long turretYawUdeg, long dxUm, long dzUm, bool limitElevation,
            long minElevUdeg, long maxElevUdeg, long pitchStep, long riseUm, ref long pitchUdeg, long aimEpsilonUdeg)
        {
            long desired = SimBallistics.Atan2Udeg(dxUm, dzUm);
            long center = hullYawUdeg + mountDirUdeg;
            if (yawStep < 0 || halfUdeg <= 0)
            {
                turretYawUdeg = center;
            }
            else
            {
                long rel = WrapUdeg(desired - center);
                long clamped = rel;
                if (clamped > halfUdeg)
                    clamped = halfUdeg;
                else if (clamped < -halfUdeg)
                    clamped = -halfUdeg;
                long t = turretYawUdeg;
                long d = WrapUdeg(center + clamped - t);
                if (d > yawStep)
                    t += yawStep;
                else if (d < -yawStep)
                    t -= yawStep;
                else
                    t = center + clamped;
                turretYawUdeg = t;
            }
            bool pitchReady = true;
            if (limitElevation)
            {
                long dxmm = dxUm / 1000;
                long dzmm = dzUm / 1000;
                long distXZUm = (long)SimBallistics.ISqrt(
                    checked((ulong)(dxmm * dxmm + dzmm * dzmm))) * 1000;
                long pitch = SimBallistics.Atan2Udeg(riseUm, distXZUm);
                long goal = pitch;
                if (goal > maxElevUdeg)
                    goal = maxElevUdeg;
                else if (goal < minElevUdeg)
                    goal = minElevUdeg;
                long delta = goal - pitchUdeg;
                long c = delta;
                if (c > pitchStep)
                    c = pitchStep;
                else if (c < -pitchStep)
                    c = -pitchStep;
                pitchUdeg += c;
                long err = pitch - pitchUdeg;
                if (err < 0)
                    err = -err;
                pitchReady = pitch >= minElevUdeg && pitch <= maxElevUdeg && err <= aimEpsilonUdeg;
            }
            long aimErr = WrapUdeg(desired - turretYawUdeg);
            if (aimErr < 0)
                aimErr = -aimErr;
            return pitchReady && aimErr <= aimEpsilonUdeg;
        }

        // Integer flanking memory: same 10 s window, 32 slots, saturation
        // eviction, and 60-degree flank rule as FlankMemory, with times in
        // milliseconds and bearings in microdegrees. Multiplier in
        // per-mille (1500 flanked, 1000 otherwise).
        public sealed class SimFlankMemory
        {
            public const long WindowMs = 10000L;
            public const long MinUdeg = 60000000L;
            public const long RedundantUdeg = 5000000L;
            const int Capacity = 32;

            readonly long[] times = new long[Capacity];
            readonly int[] bearings = new int[Capacity];
            int count;

            internal void WriteState(BinaryWriter writer)
            {
                writer.Write(count);
                for (int i = 0; i < count; i++)
                {
                    writer.Write(times[i]);
                    writer.Write(bearings[i]);
                }
            }

            internal void ReadState(BinaryReader reader)
            {
                count = reader.ReadInt32();
                if ((uint)count > Capacity) throw new InvalidDataException("Invalid flank history size.");
                for (int i = 0; i < count; i++)
                {
                    times[i] = reader.ReadInt64();
                    bearings[i] = reader.ReadInt32();
                }
            }

            public bool WouldFlank(long nowMs, int bearingUdeg)
            {
                Prune(nowMs);
                for (var i = 0; i < count; i++)
                {
                    if (AngDiffUdeg(bearingUdeg, bearings[i]) > MinUdeg)
                        return true;
                }
                return false;
            }

            public int RecordAndBonus(long nowMs, int bearingUdeg)
            {
                Prune(nowMs);
                var flanked = false;
                for (var i = 0; i < count; i++)
                {
                    if (AngDiffUdeg(bearingUdeg, bearings[i]) > MinUdeg)
                    {
                        flanked = true;
                        break;
                    }
                }
                if (count >= Capacity)
                    EvictRedundant();
                times[count] = nowMs;
                bearings[count] = bearingUdeg;
                count++;
                return flanked ? 1500 : 1000;
            }

            void EvictRedundant()
            {
                var victim = 0;
                var found = false;
                for (var i = 0; i < count - 1 && !found; i++)
                {
                    for (var j = i + 1; j < count; j++)
                    {
                        if (AngDiffUdeg(bearings[i], bearings[j]) < RedundantUdeg)
                        {
                            victim = i;
                            found = true;
                            break;
                        }
                    }
                }
                for (var k = victim; k < count - 1; k++)
                {
                    times[k] = times[k + 1];
                    bearings[k] = bearings[k + 1];
                }
                count--;
            }

            internal static long AngDiffUdeg(int a, int b)
            {
                long diff = (long)a - b;
                if (diff < 0)
                    diff = -diff;
                diff = diff % 360000000L;
                if (diff > 180000000L)
                    diff = 360000000L - diff;
                return diff;
            }

            void Prune(long nowMs)
            {
                var kept = 0;
                for (var i = 0; i < count; i++)
                {
                    if (nowMs - times[i] > WindowMs)
                        continue;
                    times[kept] = times[i];
                    bearings[kept] = bearings[i];
                    kept++;
                }
                count = kept;
            }
        }
    }
}
