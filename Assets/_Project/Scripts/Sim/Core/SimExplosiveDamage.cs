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

    public enum SimBurstProfile : byte { Legacy, FragmentDominant, Mixed, PressureOnly }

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

    // Fixed-point mirror of the Runtime ExplosiveDamage equation.
    // Distances are micrometers, damage is milli-HP, dimensionless ratios
    // and chances are Q30. Roll consumption order (blast, frag, front
    // armor) matches the float resolver exactly, so equal seeds produce
    // equal streams; per-shot values then differ only by the equation
    // rounding the gate measures.
    public static class SimDamage
    {
        public const int LethalExpectedMhp = 20000;
        public const int CasualtyExpectedMhp = 5000;
        public const long MinSlantUm = 500000L;
        public const int FragDamageMhp = 12000;

        public static int GroundCasualtyPressureMhp(SimBurstProfile profile)
        {
            if (profile == SimBurstProfile.FragmentDominant)
                return 250;
            // 30/7 HP, rounded to milli-HP like the float boundary.
            return profile == SimBurstProfile.Mixed ? 4286 : CasualtyExpectedMhp;
        }

        public static long SlantUm(long rUm, long burstHUm)
        {
            long rmm = rUm / 1000;
            long hmm = burstHUm / 1000;
            long s = (long)SimBallistics.ISqrt(checked((ulong)(rmm * rmm + hmm * hmm)));
            long slant = s * 1000;
            return slant < MinSlantUm ? MinSlantUm : slant;
        }

        public static long ExpectedDamageMhp(long lethalRUm, long casualtyRUm,
            int casualtyDmgMhp, int maxDmgMhp, long burstHUm, bool purePressure, long rUm)
        {
            long slant = SlantUm(rUm, burstHUm);
            if (purePressure && slant > casualtyRUm)
                return 0;
            long peak = purePressure ? long.MaxValue : maxDmgMhp;
            long d;
            if (slant < lethalRUm)
            {
                long n = SimFixed.DivQ30(
                    SimFixed.LnQ30(SimFixed.RatioQ30(maxDmgMhp, LethalExpectedMhp)),
                    SimFixed.LnQ30(SimFixed.RatioQ30(lethalRUm / 1000, 500L)));
                d = (LethalExpectedMhp * SimFixed.PowQ30(
                    SimFixed.RatioQ30(lethalRUm / 1000, slant / 1000), n)) >> 30;
            }
            else
            {
                long n = SimFixed.DivQ30(
                    SimFixed.LnQ30(SimFixed.RatioQ30(LethalExpectedMhp, CasualtyExpectedMhp)),
                    SimFixed.LnQ30(SimFixed.RatioQ30(casualtyRUm / 1000, lethalRUm / 1000)));
                d = (casualtyDmgMhp * SimFixed.PowQ30(
                    SimFixed.RatioQ30(casualtyRUm / 1000, slant / 1000), n)) >> 30;
            }
            return d < peak ? d : peak;
        }

        public static long FragHitChanceQ30(long casualtyRUm, long sUm)
        {
            long s = sUm < MinSlantUm ? MinSlantUm : sUm;
            long crmm = casualtyRUm / 1000;
            long smm = s / 1000;
            long k = 3L * crmm * crmm / 10;
            long arg = -((k << 30) / (smm * smm));
            return SimFixed.OneQ30 - SimFixed.ExpQ30(arg);
        }

        public static long BlastTransmissionQ30(long obstructionUm)
        {
            if (obstructionUm <= 0)
                return SimFixed.OneQ30;
            long frac = (obstructionUm << 30) / 2000000L;
            if (frac > SimFixed.OneQ30)
                frac = SimFixed.OneQ30;
            return SimFixed.OneQ30 - ((3L * frac) >> 2);
        }

        // Squared ratio (a/b)^2 in Q30 via a 2^15 intermediate, so a
        // 260:1 radius ratio never overflows 64 bits.
        internal static long RatioSqQ30(long aMm, long bMm)
        {
            long q = (aMm << 15) / bMm;
            return q * q;
        }

        public static int ResolveGroundBurstMhp(SimBurstProfile profile,
            long lethalRUm, long casualtyRUm, int casualtyPressureMhp, int peakPressureMhp,
            long burstHUm, long craterRUm, long rUm, long blastTransmissionQ30,
            long fragmentExposureQ30, int blastArmor, int directArmor,
            bool exposedFrontArmor, ref SimXorShift rng)
        {
            long slant = SlantUm(rUm, burstHUm);
            bool insideCrater = rUm <= craterRUm;
            if (insideCrater)
            {
                blastTransmissionQ30 = SimFixed.OneQ30;
                fragmentExposureQ30 = SimFixed.OneQ30;
            }
            long crmm = casualtyRUm / 1000;
            long slmm = slant / 1000;
            long lrmm = lethalRUm / 1000;
            long pressure;
            long fragChance;
            int fragDamageMhp;
            if (profile == SimBurstProfile.FragmentDominant)
            {
                pressure = (casualtyPressureMhp * crmm * crmm) / (slmm * slmm);
                if (pressure > peakPressureMhp)
                    pressure = peakPressureMhp;
                if (slant <= lethalRUm)
                    fragChance = SimFixed.OneQ30;
                else
                {
                    long n = slant <= casualtyRUm ? SimFixed.DivQ30(SimFixed.LnQ30(2L << 30),
                        SimFixed.LnQ30(SimFixed.RatioQ30(crmm, lrmm))) : 3L << 30;
                    fragChance = SimFixed.PowQ30(SimFixed.RatioQ30(crmm, slmm), n) >> 1;
                    if (fragChance > SimFixed.OneQ30)
                        fragChance = SimFixed.OneQ30;
                }
                fragDamageMhp = 11000;
            }
            else
            {
                bool pure = profile == SimBurstProfile.PressureOnly;
                if (pure && slant > casualtyRUm)
                    pressure = 0;
                else if (slant < lethalRUm)
                {
                    long m = SimFixed.DivQ30(
                        SimFixed.LnQ30(SimFixed.RatioQ30(peakPressureMhp, LethalExpectedMhp)),
                        SimFixed.LnQ30(SimFixed.RatioQ30(lrmm, 500L)));
                    pressure = (LethalExpectedMhp * SimFixed.PowQ30(
                        SimFixed.RatioQ30(lrmm, slmm), m)) >> 30;
                    if (pressure > peakPressureMhp)
                        pressure = peakPressureMhp;
                }
                else
                {
                    long n = SimFixed.DivQ30(
                        SimFixed.LnQ30(SimFixed.RatioQ30(LethalExpectedMhp, casualtyPressureMhp)),
                        SimFixed.LnQ30(SimFixed.RatioQ30(crmm, lrmm)));
                    pressure = (casualtyPressureMhp * SimFixed.PowQ30(
                        SimFixed.RatioQ30(crmm, slmm), n)) >> 30;
                }
                fragChance = pure ? 0L : RatioSqQ30(crmm, slmm) >> 2;
                if (fragChance > SimFixed.OneQ30)
                    fragChance = SimFixed.OneQ30;
                fragDamageMhp = FragDamageMhp;
            }
            long blast = ((((pressure * blastTransmissionQ30) >> 30) *
                ((SimFixed.OneQ30 >> 1) + rng.NextQ30())) >> 30);
            blast -= blastArmor;
            if (blast < 0)
                blast = 0;
            long frag = 0;
            if (rng.NextQ30() < ((fragmentExposureQ30 * fragChance) >> 30))
            {
                frag = fragDamageMhp - directArmor;
                if (frag < 0)
                    frag = 0;
            }
            long total = blast + frag;
            if (exposedFrontArmor && !insideCrater && total > 0)
                total = ApplyFrontArmorMhp(total, ref rng);
            return (int)Math.Min(int.MaxValue, total);
        }

        static int ResolveComponentsMhp(long lethalRUm, long casualtyRUm,
            int casualtyDmgMhp, int maxDmgMhp, long burstHUm, bool purePressure,
            long rUm, long blastMultiplierQ30, long fragmentExposureQ30, int blastArmor,
            int directArmor, bool exposedFrontArmor, ref SimXorShift rng)
        {
            long e = (ExpectedDamageMhp(lethalRUm, casualtyRUm, casualtyDmgMhp, maxDmgMhp,
                burstHUm, purePressure, rUm) * blastMultiplierQ30) >> 30;
            // The armor-adjusted expectation can exceed int.MaxValue.
            // Split the roll to avoid an overflowing Q30 product.
            long adjusted = e + 2L * blastArmor;
            long roll = (SimFixed.OneQ30 >> 1) + rng.NextQ30();
            long blast = (adjusted >> 30) * roll
                + (((adjusted & (SimFixed.OneQ30 - 1)) * roll) >> 30) - blastArmor;
            long frag = 0;
            long fragRoll = rng.NextQ30();
            if (fragmentExposureQ30 > 0 && !purePressure && fragRoll <
                ((fragmentExposureQ30 *
                    FragHitChanceQ30(casualtyRUm, SlantUm(rUm, burstHUm))) >> 30))
            {
                frag = FragDamageMhp - directArmor;
                if (frag < 0)
                    frag = 0;
            }
            long total = blast + frag;
            if (exposedFrontArmor)
                total = ApplyFrontArmorMhp(total, ref rng);
            if (total < 1000L)
                total = 1000L;
            return (int)Math.Min(int.MaxValue, total);
        }

        static long ApplyFrontArmorMhp(long damageMhp, ref SimXorShift rng)
        {
            // 0.5 + 0.4 * rng, matching FrontalArmorMin/Max (0.4 in Q30
            // is 429496730, baked in like the CORDIC table).
            long reduction = (SimFixed.OneQ30 >> 1) +
                ((429496730L * rng.NextQ30()) >> 30);
            return (damageMhp * (SimFixed.OneQ30 - reduction)) >> 30;
        }

        public static int ResolveExposedDamageMhp(long lethalRUm, long casualtyRUm,
            int casualtyDmgMhp, int maxDmgMhp, long burstHUm, bool purePressure,
            long craterRUm, long rUm, long blastMultiplierQ30, long fragmentExposureQ30,
            int blastArmor, bool exposedFrontArmor, ref SimXorShift rng)
        {
            bool insideCrater = rUm <= craterRUm;
            return ResolveComponentsMhp(lethalRUm, casualtyRUm, casualtyDmgMhp, maxDmgMhp,
                burstHUm, purePressure, rUm,
                insideCrater ? SimFixed.OneQ30 : blastMultiplierQ30,
                insideCrater ? SimFixed.OneQ30 : fragmentExposureQ30, blastArmor, 0,
                !insideCrater && exposedFrontArmor, ref rng);
        }

        public static int ResolveDamageMhp(long lethalRUm, long casualtyRUm,
            int casualtyDmgMhp, int maxDmgMhp, long burstHUm, bool purePressure,
            long craterRUm, long rUm, long coverMultQ30, long coverSkylineUdeg,
            int blastArmor, ref SimXorShift rng)
        {
            bool insideCover = rUm <= craterRUm;
            long s, c;
            SimBallistics.SinCosQ30(coverSkylineUdeg, out s, out c);
            bool blocked = !insideCover &&
                burstHUm / 1000 * c < rUm / 1000 * s;
            return ResolveComponentsMhp(lethalRUm, casualtyRUm, casualtyDmgMhp, maxDmgMhp,
                burstHUm, purePressure, rUm, insideCover ? SimFixed.OneQ30 : coverMultQ30,
                blocked ? 0L : SimFixed.OneQ30, blastArmor, 0, false, ref rng);
        }

        public static int ResolveShadowedDamageMhp(long lethalRUm, long casualtyRUm,
            int casualtyDmgMhp, int maxDmgMhp, long burstHUm, bool purePressure,
            long craterRUm, long rUm, long obstructionUm, int blastArmor, ref SimXorShift rng)
        {
            return ResolveExposedDamageMhp(lethalRUm, casualtyRUm, casualtyDmgMhp, maxDmgMhp,
                burstHUm, purePressure, craterRUm, rUm,
                BlastTransmissionQ30(obstructionUm),
                obstructionUm > 0 ? 0L : SimFixed.OneQ30, blastArmor, false, ref rng);
        }
    }
}
