using System;

namespace Sim.Core
{
    // Exact integer port of the Runtime XorShift stream (same transitions,
    // same seeds, same order of draws). NextQ30 exposes a draw scaled to
    // Q30: the float NextUnit multiplies the top 24 bits by 2^-24, so the
    // exact Q30 equivalent is those bits shifted left by 6.
    public struct SimXorShift
    {
        uint state;
        internal uint State => state;

        public SimXorShift(uint seed)
        {
            state = seed != 0 ? seed : 1u;
        }

        public static uint MixSeed(uint seed)
        {
            var z = seed + 0x9E3779B9u;
            z = (z ^ (z >> 15)) * 0x85EBCA6Bu;
            z = (z ^ (z >> 13)) * 0xC2B2AE35u;
            return z ^ (z >> 16);
        }

        public long NextQ30()
        {
            var x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return (long)(x >> 8) << 6;
        }
    }

    // Fixed-point scalar core for the damage equation (ADR-001 Q1):
    // natural log, exp, and power in Q30, all deterministic by
    // construction. Log uses exponent/mantissa decomposition with an
    // atanh series; exp uses range reduction plus Taylor; pow composes
    // them. Ratios arrive pre-scaled (mm for distances, milli-HP for
    // damage) so every intermediate provably fits 64 bits; checked
    // arithmetic fails closed outside the documented equation ranges.
    public static class SimFixed
    {
        public const long OneQ30 = 1L << 30;
        public const long Ln2Q30 = 744261118L;

        // Ratio of same-unit longs as Q30. Callers pass mm (distances, at
        // most ~1e7) or milli-HP (at most ~2e7) so the shifted remainder
        // always fits; checked() fails closed otherwise.
        public static long RatioQ30(long num, long den)
        {
            long qi = num / den;
            long r = num % den;
            return checked(qi * OneQ30 + (r * OneQ30) / den);
        }

        // Quotient of two Q30 values as Q30 (log-ratio exponents).
        public static long DivQ30(long p, long q)
        {
            long qi = p / q;
            long r = p % q;
            if ((q >> 5) == 0)
                return checked(qi * OneQ30 + (r * OneQ30) / q);
            return checked(qi * OneQ30 + ((r >> 5) * OneQ30) / (q >> 5));
        }

        // Natural log of a positive Q30 value, result Q30.
        public static long LnQ30(long x)
        {
            if (x <= 0)
                throw new ArgumentOutOfRangeException("x");
            int bl = 0;
            ulong t = (ulong)x;
            while (t > 1)
            {
                t >>= 1;
                bl++;
            }
            int k = bl - 30;
            long m = k >= 0 ? x >> k : x << -k;
            // u = t / (t + 2) with t = tq / 2^30, in Q30.
            long tq = m - OneQ30;
            long u = (tq << 30) / (tq + (OneQ30 << 1));
            long u2 = (u * u) >> 30;
            long acc = u;
            long term = u;
            for (int n = 3; n <= 11; n += 2)
            {
                term = (term * u2) >> 30;
                acc += term / n;
            }
            return checked((long)k * Ln2Q30 + (acc << 1));
        }

        // e^x for a Q30 exponent, result Q30. Arguments at or below -25
        // underflow to zero; arguments above the equation range throw.
        public static long ExpQ30(long x)
        {
            if (x <= -25L * OneQ30)
                return 0;
            long q = x / Ln2Q30;
            if (x < 0 && x % Ln2Q30 != 0)
                q--;
            if (q > 40)
                throw new ArgumentOutOfRangeException("x");
            long r = x - q * Ln2Q30;
            long e = OneQ30 + r;
            long term = r;
            for (int n = 2; n <= 13; n++)
            {
                term = ((term * r) >> 30) / n;
                e += term;
            }
            if (q >= 0)
                return e << (int)q;
            return e >> (int)-q;
        }

        // base^exp for a positive Q30 base, result Q30. Both shifts
        // divide by 2^30 jointly, so the product is the Q30 exponent.
        public static long PowQ30(long b, long e)
        {
            long arg = (e >> 15) * (LnQ30(b) >> 15);
            return ExpQ30(arg);
        }
    }
}
