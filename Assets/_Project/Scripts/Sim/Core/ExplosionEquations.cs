using System;

namespace Sim.Core
{
    [Flags]
    public enum ExplosionWarnings
    {
        None = 0, BelowLethalMinimum = 1, LethalImpossible = 2,
        CasualtyImpossible = 4, CasualtyClamped = 8
    }

    // Prepared once per definition. All probabilities and unit vectors are Q30.
    // See Docs/explosives_v0.2.0.md. Geometry supplies nine merged path lengths.
    public readonly struct ExplosionEquations
    {
        const long One = SimFixed.OneQ30;
        const long LethalChance = (96 * One + 50) / 100;
        const int ReferenceArea = 5000;
        const int Samples = 9;
        const int DamageBits = 16;
        const int WeakShift = 2;
        const long WeakAtCasualty = 3 * One / 4;
        const int WeakBaseLimitMhp = 6000;
        readonly int weakSourceMhp;
        readonly int lethal, casualty, blast, frag, scale, halfDepth;
        public readonly int SearchCm, BlastSearchCm, LastBlastCm;
        public readonly long CasualtyChanceQ30, LethalOutcomeQ30, CasualtyOutcomeQ30, OverNineAtCasualtyQ30;
        public readonly ExplosionWarnings Warnings;

        public ExplosionEquations(int lethalCm, int casualtyCm, int blastMhp, int fragMhp,
            int scaleCm = 500, int halfDepthCm = 50)
        {
            if (casualtyCm <= 0 || casualtyCm > int.MaxValue / 5)
                throw new ArgumentOutOfRangeException(nameof(casualtyCm));
            if (lethalCm < 0 || lethalCm >= casualtyCm || (fragMhp > 0 && lethalCm == 0))
                throw new ArgumentOutOfRangeException(nameof(lethalCm));
            if (blastMhp < 0 || fragMhp < 0 || scaleCm <= 0 || halfDepthCm <= 0)
                throw new ArgumentException("Damage must be nonnegative and blast scales positive.");

            lethal = lethalCm;
            casualty = casualtyCm;
            blast = blastMhp;
            frag = fragMhp;
            // Keep quarter-milli-HP precision until after the damage roll.
            weakSourceMhp = Math.Min(frag, WeakBaseLimitMhp << WeakShift);
            scale = scaleCm;
            halfDepth = halfDepthCm;
            SearchCm = casualty * 5;
            LastBlastCm = -1;
            BlastSearchCm = 0;
            if (blast >= 1000)
            {
                // Compare the exact squared boundary before rounding to whole centimeters.
                ulong scaled = checked((ulong)blast * (ulong)scale * (ulong)scale);
                ulong root = SimBallistics.ISqrt(scaled / 1000);
                LastBlastCm = checked((int)root - scale);
                BlastSearchCm = LastBlastCm + (root * root * 1000 == scaled ? 0 : 1);
                if (BlastSearchCm > SearchCm)
                {
                    long sum = (long)SearchCm + scale;
                    long limit = 1000 * sum * sum / ((long)scale * scale);
                    throw new ArgumentException($"Blast search radius {BlastSearchCm} cm exceeds {SearchCm} cm. Maximum compatible base damage is {limit} milli-HP.");
                }
            }

            Warnings = ExplosionWarnings.None;
            LethalOutcomeQ30 = CasualtyOutcomeQ30 = CasualtyChanceQ30 = OverNineAtCasualtyQ30 = 0;
            if (frag == 0) return;
            long lethalSuccess = Success(frag, 10001);
            long full = Success(frag, 4001);
            long mixture = Mixture(frag, weakSourceMhp, 4001);
            if (frag < 20000) Warnings |= ExplosionWarnings.BelowLethalMinimum;
            if (lethalSuccess * 100 <= 95 * One) Warnings |= ExplosionWarnings.LethalImpossible;
            if (full < One / 2) Warnings |= ExplosionWarnings.CasualtyImpossible;
            if (mixture * LethalChance < One * One / 2)
                Warnings |= ExplosionWarnings.CasualtyClamped;
            CasualtyChanceQ30 = mixture == 0 ? LethalChance :
                Math.Min(LethalChance, (One * One / 2 + mixture / 2) / mixture);
            LethalOutcomeQ30 = Outcome(LethalChance, lethalSuccess);
            CasualtyOutcomeQ30 = Outcome(CasualtyChanceQ30, mixture);
            OverNineAtCasualtyQ30 = Outcome(CasualtyChanceQ30, Mixture(frag, weakSourceMhp, 9001));
        }

        static long Mixture(int full, int weak, long minimum) =>
            Mul(One - WeakAtCasualty, Success(full, minimum)) +
            Mul(WeakAtCasualty, Success(weak, minimum << WeakShift));

        // NextQ30 has 24 random bits. Count draws whose truncated result meets the threshold.
        static long Success(long damage, long minimum)
        {
            const long count = 1L << 24;
            long first = (minimum * count + damage - 1) / damage - count / 2;
            return (count - Math.Clamp(first, 0L, count)) << 6;
        }

        static long Outcome(long chance, long success) => (((chance + 63) & ~63L) * success) >> 30;
        static long Mul(long a, long b) => a * b >> 30;

        // Epicenter relative to the box center in its local axes. Round to the nearest cm.
        public static int ClosestDistanceCm(int x, int y, int z, int width, int length, int height)
        {
            checked
            {
                long dx = Math.Max(0, 2 * Math.Abs((long)x) - width);
                long dy = Math.Max(0, 2 * Math.Abs((long)y) - length);
                long dz = Math.Max(0, 2 * Math.Abs((long)z) - height);
                ulong twice = SimBallistics.ISqrt((ulong)(dx * dx + dy * dy + dz * dz));
                return (int)((twice + 1) / 2);
            }
        }

        // Direction components are box-local. At coincident centers use the largest face.
        public static long ProjectedAreaCm2(int width, int length, int height, long ux, long uy, long uz)
        {
            checked
            {
                long side = (long)length * height, front = (long)width * height, top = (long)width * length;
                if (ux == 0 && uy == 0 && uz == 0) return Math.Max(side, Math.Max(front, top));
                return (side * Math.Abs(ux) + front * Math.Abs(uy) + top * Math.Abs(uz) + One / 2) >> 30;
            }
        }

        public long WeakeningQ30(int cm)
        {
            if (cm <= lethal) return 0;
            if (cm <= casualty) return (cm - lethal) * WeakAtCasualty / (casualty - lethal);
            return WeakAtCasualty + (Math.Min(cm, SearchCm) - casualty) * (One - WeakAtCasualty) / (SearchCm - casualty);
        }

        public long UnobstructedQ30(int cm, long areaCm2)
        {
            if (cm < 0) throw new ArgumentOutOfRangeException(nameof(cm));
            if (frag == 0 || cm >= SearchCm || areaCm2 <= 0) return 0;
            long p;
            if (cm <= lethal)
            {
                long r = cm * One / lethal;
                p = One - Mul(One - LethalChance, Mul(r, r));
            }
            else if (cm <= casualty)
                p = LethalChance - (LethalChance - CasualtyChanceQ30) * (cm - lethal) / (casualty - lethal);
            else
            {
                long a = (SearchCm - cm) * One / (SearchCm - casualty);
                long b = casualty * One / cm;
                p = Mul(CasualtyChanceQ30, Mul(Mul(a, a), Mul(b, b)));
            }
            if (areaCm2 == ReferenceArea || p == One || p == 0) return p;
            // Bound the exponent before multiplication for large building silhouettes.
            long magnitude = -SimFixed.LnQ30(One - p);
            if (magnitude <= 0) return 0;
            if (areaCm2 >= 25 * One * ReferenceArea / magnitude) return One;
            return One - SimFixed.ExpQ30(-magnitude * areaCm2 / ReferenceArea);
        }

        public long TransmissionQ30(int depthCm)
        {
            if (depthCm < 0) throw new ArgumentOutOfRangeException(nameof(depthCm));
            return SimFixed.ExpQ30(-SimFixed.Ln2Q30 * depthCm / halfDepth);
        }

        public long BlastFalloffQ30(int cm)
        {
            if (cm < 0) throw new ArgumentOutOfRangeException(nameof(cm));
            if (blast < 1000 || cm > LastBlastCm) return 0;
            long ratio = scale * One / ((long)scale + cm);
            return Mul(ratio, ratio);
        }

        // Use the same target seed for the early-out and ResolveMhp. The caller mixes
        // explosion and target identifiers once, independent of candidate enumeration.
        static long Draw(uint seed, uint purpose) =>
            new SimXorShift(SimXorShift.MixSeed(seed ^ purpose)).NextQ30();

        public bool NeedsExposure(int cm, long areaCm2, uint seed)
        {
            if (cm < 0) throw new ArgumentOutOfRangeException(nameof(cm));
            return (blast >= 1000 && cm <= LastBlastCm) || Draw(seed, 1) < UnobstructedQ30(cm, areaCm2);
        }

        // Carry 16 fractional bits of milli-HP through armor, elevation and the shared roll.
        static long ScaleDamage(long value, long factor) =>
            (value >> 30) * factor + (((value & (One - 1)) * factor) >> 30);

        public int ResolveMhp(int cm, long areaCm2, ReadOnlySpan<int> depthsCm, int frontFaceMask,
            bool armoredInFrontArc, bool aboveTop, int directArmorMhp, int blastArmorMhp, uint seed)
        {
            if (cm < 0 || directArmorMhp < 0 || blastArmorMhp < 0)
                throw new ArgumentException("Distance and armor must be nonnegative.");
            if (depthsCm.Length != Samples) throw new ArgumentException("Expected nine exposure depths.");
            int clear = 0, clearMask = 0;
            long transmission = 0;
            for (int i = 0; i < Samples; i++)
            {
                int depth = depthsCm[i];
                if (depth < 0) throw new ArgumentOutOfRangeException(nameof(depthsCm));
                if (depth == 0)
                {
                    clear++;
                    clearMask |= 1 << i;
                    transmission += One;
                }
                else if (cm <= LastBlastCm) transmission += TransmissionQ30(depth);
            }

            long total = 0;
            if (Draw(seed, 1) < UnobstructedQ30(cm, areaCm2) * clear / Samples)
            {
                bool weak = Draw(seed, 2) < WeakeningQ30(cm);
                int shift = 30 - DamageBits + (weak ? WeakShift : 0);
                long rolled = (long)(weak ? weakSourceMhp : frag) * (One / 2 + Draw(seed, 3)) >> shift;
                total = Math.Max(0, rolled - ((long)directArmorMhp << DamageBits));
                if (aboveTop) total += total / 4;
            }
            if (cm <= LastBlastCm)
            {
                long rolled = (long)blast * (One / 2 + Draw(seed, 4)) >> (30 - DamageBits);
                long pressure = ScaleDamage(ScaleDamage(rolled, BlastFalloffQ30(cm)), transmission / Samples);
                total += Math.Max(0, pressure - ((long)blastArmorMhp << DamageBits));
            }
            if (armoredInFrontArc && clearMask != 0 && (clearMask & ~frontFaceMask) == 0)
                total = ScaleDamage(total, One / 2 - Mul(429496730L, Draw(seed, 5)));
            return (int)Math.Min(int.MaxValue, total >> DamageBits);
        }
    }
}
