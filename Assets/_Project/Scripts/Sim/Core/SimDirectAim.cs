using System;

namespace Sim.Core
{
    // Fixed-point port of the Runtime DirectAim Gaussian (ADR-001 Q1):
    // per-shot aim dispersion plus the sigma calibration and aim
    // normalization around it. Positions are micrometers, sigma and
    // direction cosines are Q30. The float model disperses the aim point
    // with a Box-Muller pair scaled by angle * distance around an
    // orthonormal basis perpendicular to the shot; this mirrors that
    // structure exactly, drawing the same two stream values per shot.
    // Helpers used: SimXorShift (same stream), SimFixed.LnQ30,
    // SimBallistics.ISqrt and CORDIC SinCosQ30.
    public static class SimDirectAim
    {
        // 500 m reference range, mirrors DirectAim.ReferenceRangeM.
        public const long ReferenceRangeUm = 500000000L;

        // (a*b)>>30, floor, exact for the operand bounds used here
        // (|a| <= 2^43, |b| <= 2^40): both halves are split at 2^15 so
        // no intermediate exceeds 2^59. Plain (a*b)>>30 overflows long
        // once degenerate sigmas push aim offsets past ~900 m.
        internal static long MulHalf(long a, long b)
        {
            long a1 = a >> 15;
            long a0 = a - a1 * 32768L;
            long b1 = b >> 15;
            long b0 = b - b1 * 32768L;
            long mid = checked(a1 * b0 + a0 * b1);
            return checked(a1 * b1 + ((mid * 32768L + a0 * b0) >> 30));
        }

        // sqrt(x) in Q30 for 0 <= x <= 64 (Q30). Below 8 the direct
        // shift is exact to 1 ulp. The wide form covers the Box-Muller
        // -2*ln range (<= 41.5): the raw ISqrt lands 15 bits low, which
        // would cost 3e-5 relative, so one Newton step with an exact
        // Q30 correction quotient refines it to ~1e-9.
        internal static long SqrtQ30(long x)
        {
            if (x <= 0)
                return 0;
            if (x < (8L << 30))
                return (long)SimBallistics.ISqrt((ulong)checked(x << 30));
            long r0 = checked((long)SimBallistics.ISqrt((ulong)x) << 15);
            long qi = x / r0;
            long rem = x % r0;
            long remHi = rem >> 15;
            long remLo = rem - (remHi << 15);
            long fracHi = checked(((remHi << 30) / r0) << 15);
            long fracLo = (remLo << 30) / r0;
            long frac = checked(fracHi + fracLo);
            long div = checked((qi << 30) + frac);
            return (r0 + div) >> 1;
        }

        // Unit vector of a micrometer offset in Q30. Under 1000 m the
        // squares fit in long, so the direction keeps micrometer
        // precision; beyond that (ray shots run to 10 km) the millimeter
        // form takes over with ~1e-7 relative error. False when all zero.
        static bool UnitQ30(long dxUm, long dyUm, long dzUm,
            out long fx, out long fy, out long fz)
        {
            long ax = dxUm < 0 ? -dxUm : dxUm;
            long ay = dyUm < 0 ? -dyUm : dyUm;
            long az = dzUm < 0 ? -dzUm : dzUm;
            long max = ax > ay ? (ax > az ? ax : az) : (ay > az ? ay : az);
            if (max == 0)
            {
                fx = fy = fz = 0;
                return false;
            }
            if (max <= 1000000000L)
            {
                long len = (long)SimBallistics.ISqrt((ulong)checked(
                    dxUm * dxUm + dyUm * dyUm + dzUm * dzUm));
                if (len <= 0)
                {
                    fx = fy = fz = 0;
                    return false;
                }
                fx = checked((dxUm << 30) / len);
                fy = checked((dyUm << 30) / len);
                fz = checked((dzUm << 30) / len);
                return true;
            }
            long dxmm = dxUm / 1000;
            long dymm = dyUm / 1000;
            long dzmm = dzUm / 1000;
            long lenmm = (long)SimBallistics.ISqrt((ulong)checked(
                dxmm * dxmm + dymm * dymm + dzmm * dzmm));
            if (lenmm <= 0)
            {
                fx = fy = fz = 0;
                return false;
            }
            fx = checked((dxmm << 30) / lenmm);
            fy = checked((dymm << 30) / lenmm);
            fz = checked((dzmm << 30) / lenmm);
            return true;
        }

        // Sine and cosine of a microdegree angle in Q30 over the full
        // circle. The CORDIC kernel converges only inside +-99.7
        // degrees, so outer quadrants fold back to +-90 first.
        internal static void SinCosFull(long microdeg, out long sin, out long cos)
        {
            if (microdeg > 90000000L)
            {
                SimBallistics.SinCosQ30(180000000L - microdeg, out sin, out cos);
                cos = -cos;
            }
            else if (microdeg < -90000000L)
            {
                SimBallistics.SinCosQ30(-180000000L - microdeg, out sin, out cos);
                cos = -cos;
            }
            else
            {
                SimBallistics.SinCosQ30(microdeg, out sin, out cos);
            }
        }

        // Exact Q30 quotient for bounded ratios (|n/d| <= 7): reciprocal
        // keeps every intermediate under 2^63. Both Acklam denominators
        // stay positive here (central D in (0, 1], tail D >= 1), so a
        // non-positive denominator falls back to the shared divider
        // instead of silently flipping sign. The shared DivQ30 >>5
        // shortcut is too coarse for these small quotients (~1e-5).
        static long ExactQuotient(long n, long d)
        {
            if (d <= 0)
                return SimFixed.DivQ30(n, d);
            long e = (1L << 60) / d;
            return checked((n * e) >> 30);
        }

        // Acklam central polynomial in Q30 by Horner with MulHalf (the
        // raw coefficients reach 275, so plain Q30 products overflow).
        // Mirrors the float nesting order exactly.
        static long CentralQ30(long q)
        {
            long r = MulHalf(q, q);
            long n = -42624146959L;
            n = MulHalf(n, r) + 237239010701L;
            n = MulHalf(n, r) - 296275982101L;
            n = MulHalf(n, r) + 148560504855L;
            n = MulHalf(n, r) - 32926076208L;
            n = MulHalf(n, r) + 2691471619L;
            n = MulHalf(n, q);
            long d = -58493265688L;
            d = MulHalf(d, r) + 173501471201L;
            d = MulHalf(d, r) - 167180506630L;
            d = MulHalf(d, r) + 71727362472L;
            d = MulHalf(d, r) - 14260023235L;
            d = MulHalf(d, r) + 1073741824L;
            return ExactQuotient(n, d);
        }

        // Acklam tail polynomial in Q30 (small coefficients, but q runs
        // past 6, so plain products overflow here too).
        static long TailQ30(long q)
        {
            long n = -8358966L;
            n = MulHalf(n, q) - 346170561L;
            n = MulHalf(n, q) - 2577794572L;
            n = MulHalf(n, q) - 2737754468L;
            n = MulHalf(n, q) + 4697259855L;
            n = MulHalf(n, q) + 3154829554L;
            long d = 8358753L;
            d = MulHalf(d, q) + 346246444L;
            d = MulHalf(d, q) + 2625442788L;
            d = MulHalf(d, q) + 4031265605L;
            d = MulHalf(d, q) + 1073741824L;
            return ExactQuotient(n, d);
        }

        // Quantile of the standard normal at a Q30 probability, mirroring
        // PhiInverse branch for branch (tails via sqrt(-2 ln), center via
        // the rational polynomial). Result is Q30.
        static long PhiInverseQ30(long p)
        {
            const long plow = 26038240L; // 0.02425f in Q30, like the float gate
            const long phigh = 1073741824L - 26038240L;
            if (p < plow)
            {
                long q = SqrtQ30(checked(-2L * SimFixed.LnQ30(p)));
                return TailQ30(q);
            }
            if (p > phigh)
            {
                long q = SqrtQ30(checked(-2L * SimFixed.LnQ30(SimFixed.OneQ30 - p)));
                return -TailQ30(q);
            }
            long c = p - (SimFixed.OneQ30 >> 1);
            return CentralQ30(c);
        }

        // Angular sigma in Q30 radians for a Q30 hit probability at the
        // reference range, mirroring SigmaFromAccuracy (0.5 m box over
        // range * quantile). Accuracy at or above 1 is perfect aim (0);
        // at or below 0 saturates at 100 rad like the float 100.0; a zero
        // or negative denominator saturates at long.MaxValue, which the
        // float side can only approach asymptotically.
        public static long SigmaQ30(long accuracyQ30, long referenceRangeUm)
        {
            if (accuracyQ30 >= SimFixed.OneQ30)
                return 0L;
            if (accuracyQ30 <= 0)
                return 100L << 30;
            long sqrtAcc = SqrtQ30(accuracyQ30);
            long p = (SimFixed.OneQ30 + sqrtAcc) >> 1;
            long phi = PhiInverseQ30(p);
            long den = MulHalf(referenceRangeUm, phi);
            if (den <= 0)
                return long.MaxValue;
            return checked((500000L << 30) / den);
        }

        public static long SigmaQ30(long accuracyQ30)
        {
            return SigmaQ30(accuracyQ30, ReferenceRangeUm);
        }



        // One dispersed aim point in micrometers, mirroring DisperseAim:
        // same orthonormal basis (up-vector swap past |fy| = 0.99),
        // same Box-Muller pair (two stream draws), same degenerate
        // shortcut when shooter and target coincide exactly.
        public static void DisperseAimUm(ref SimXorShift rng,
            long oxUm, long oyUm, long ozUm,
            long txUm, long tyUm, long tzUm, long sigmaQ30,
            out long axUm, out long ayUm, out long azUm)
        {
            long dxUm = txUm - oxUm;
            long dyUm = tyUm - oyUm;
            long dzUm = tzUm - ozUm;
            if (dxUm == 0 && dyUm == 0 && dzUm == 0)
            {
                axUm = txUm;
                ayUm = tyUm;
                azUm = tzUm;
                return;
            }
            long fx, fy, fz;
            UnitQ30(dxUm, dyUm, dzUm, out fx, out fy, out fz);
            long dxmm = dxUm / 1000;
            long dymm = dyUm / 1000;
            long dzmm = dzUm / 1000;
            long distmm = (long)SimBallistics.ISqrt((ulong)checked(
                dxmm * dxmm + dymm * dymm + dzmm * dzmm));
            long distUm = checked(distmm * 1000L);
            long hx = 0, hy = SimFixed.OneQ30, hz = 0;
            if (fy > 1063004416L || fy < -1063004416L)
            {
                hx = SimFixed.OneQ30;
                hy = 0;
            }
            long ux = ((fy * hz) >> 30) - ((fz * hy) >> 30);
            long uy = ((fz * hx) >> 30) - ((fx * hz) >> 30);
            long uz = ((fx * hy) >> 30) - ((fy * hx) >> 30);
            long ulen = SqrtQ30(checked(((ux * ux) >> 30) + ((uy * uy) >> 30) + ((uz * uz) >> 30)));
            ux = SimFixed.DivQ30(ux, ulen);
            uy = SimFixed.DivQ30(uy, ulen);
            uz = SimFixed.DivQ30(uz, ulen);
            long vx = ((fy * uz) >> 30) - ((fz * uy) >> 30);
            long vy = ((fz * ux) >> 30) - ((fx * uz) >> 30);
            long vz = ((fx * uy) >> 30) - ((fy * ux) >> 30);
            long r1 = SimFixed.OneQ30 - rng.NextQ30();
            long r2 = rng.NextQ30();
            long root = SqrtQ30(checked(-2L * SimFixed.LnQ30(r1)));
            long magQ = MulHalf(sigmaQ30, root);
            long offUm = MulHalf(magQ, distUm);
            long ang = checked((r2 * 360000000L) >> 30);
            if (ang > 180000000L)
                ang -= 360000000L;
            long sin, cos;
            SinCosFull(ang, out sin, out cos);
            long offU = MulHalf(offUm, cos);
            long offV = MulHalf(offUm, sin);
            axUm = checked(txUm + MulHalf(ux, offU) + MulHalf(vx, offV));
            ayUm = checked(tyUm + MulHalf(uy, offU) + MulHalf(vy, offV));
            azUm = checked(tzUm + MulHalf(uz, offU) + MulHalf(vz, offV));
        }

        // Unit aim direction in Q30, mirroring AimDirection (degenerate
        // aim defaults to +Z).
        public static void AimDirectionQ30(
            long oxUm, long oyUm, long ozUm,
            long axUm, long ayUm, long azUm,
            out long dxQ30, out long dyQ30, out long dzQ30)
        {
            long fx, fy, fz;
            if (!UnitQ30(axUm - oxUm, ayUm - oyUm, azUm - ozUm,
                out fx, out fy, out fz))
            {
                dxQ30 = 0;
                dyQ30 = 0;
                dzQ30 = SimFixed.OneQ30;
                return;
            }
            dxQ30 = fx;
            dyQ30 = fy;
            dzQ30 = fz;
        }
    }
}
