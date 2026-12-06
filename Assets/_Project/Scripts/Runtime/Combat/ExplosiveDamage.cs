using System;

namespace OCP
{
    public enum GroundBurstProfile : byte { Legacy, FragmentDominant, Mixed, PressureOnly }

    // Explosive DAMAGE equation. Deliberately separate from Ballistics.cs:
    // flight gets the burst to a point; this file turns a burst point into
    // damage numbers. Pure C#, deterministic, headless-capable. C# 5 only
    // (harness compiler).
    //
    // Two components, matching the design note. BLAST is smooth and always
    // applies: two-regime inverse falloff fitted to the chart anchors
    // (20 expected at lethalR = min roll still kills 10HP infantry;
    // 5 expected at casualtyR = median roll wounds). FRAG is stochastic:
    // each target is either hit by an effective fragment or not, with
    // Poisson-style hit chance falling as 1/S^2 — away from the epicenter
    // damage is a lottery, not a gradient. Shrapnel is never simulated.
    //
    // Anchors are armor-aware by construction: ResolveDamage compensates
    // the expectation by +2a pre-roll and subtracts armor post-roll, so the
    // lethal guarantee (min suffered >= 10HP inside lethalR) and the
    // casualty median hold for any infantry blast armor. Radii stay
    // target-invariant; armor bites outside the lethal zone.
    //
    // Cover is directional, not a percentage: cover with a skyline angle
    // (e.g. trench 15deg) blocks shrapnel from bursts below that elevation
    // (flat ground-burst frags) while blast transmits partially. Overhead
    // bursts defeat the trench — that is what airburst is for. Inside the
    // crater (r <= craterR) the epicenter is in the cover: everything
    // applies in full.
    public static class ExplosiveDamage
    {
        public const float LethalExpected = 20f;
        public const float CasualtyExpected = 5f;
        public const float MinSlantM = 0.5f;
        public const float FragDamage = 12f;
        public const float FragDensity = 0.3f;
        public const float FullShadowDepthM = 2f;
        public const float FullShadowBlastMultiplier = 0.25f;

        public static float GroundCasualtyPressure(GroundBurstProfile profile)
        {
            if (profile == GroundBurstProfile.FragmentDominant)
                return 0.25f;
            return profile == GroundBurstProfile.Mixed ? 30f / 7f : CasualtyExpected;
        }

        public static float ResolveGroundBurst(GroundBurstProfile profile, float lethalR, float casualtyR,
            float casualtyPressure, float peakPressure, float burstH, float craterR, float r,
            float blastTransmission, float fragmentExposure, int blastArmor, int directArmor,
            bool exposedFrontArmor, ref XorShift rng)
        {
            var slant = Math.Max(MinSlantM, MathF.Sqrt(r * r + burstH * burstH));
            var insideCrater = r <= craterR;
            if (insideCrater)
            {
                blastTransmission = 1f;
                fragmentExposure = 1f;
            }

            float pressure;
            float fragChance;
            float fragDamage;
            if (profile == GroundBurstProfile.FragmentDominant)
            {
                pressure = Math.Min(peakPressure, casualtyPressure * Pow(casualtyR / slant, 2f));
                var exponent = slant <= casualtyR
                    ? MathF.Log(2f) / MathF.Log(casualtyR / lethalR)
                    : 3f;
                fragChance = Math.Min(1f, 0.5f * Pow(casualtyR / slant, exponent));
                if (slant <= lethalR)
                    fragChance = 1f;
                fragDamage = 11f;
            }
            else
            {
                var pure = profile == GroundBurstProfile.PressureOnly;
                if (pure && slant > casualtyR)
                    pressure = 0f;
                else if (slant < lethalR)
                    pressure = Math.Min(peakPressure, LethalExpected * Pow(lethalR / slant,
                        NearExponent(peakPressure, lethalR)));
                else
                    pressure = casualtyPressure * Pow(casualtyR / slant,
                        MathF.Log(LethalExpected / casualtyPressure) / MathF.Log(casualtyR / lethalR));
                fragChance = pure ? 0f : Math.Min(1f, 0.25f * Pow(casualtyR / slant, 2f));
                fragDamage = FragDamage;
            }

            var blast = Math.Max(0f, pressure * blastTransmission * (0.5f + rng.NextUnit()) - blastArmor);
            var frag = rng.NextUnit() < fragmentExposure * fragChance ? Math.Max(0f, fragDamage - directArmor) : 0f;
            var total = blast + frag;
            if (exposedFrontArmor && !insideCrater && total > 0f)
                total = ApplyFrontArmor(total, ref rng);
            return total;
        }

        public static float FalloffExponent(float lethalR, float casualtyR)
        {
            return MathF.Log(LethalExpected / CasualtyExpected) / MathF.Log(casualtyR / lethalR);
        }

        public static float NearExponent(float maxDmg, float lethalR)
        {
            return MathF.Log(maxDmg / LethalExpected) / MathF.Log(lethalR / MinSlantM);
        }

        static float Pow(float x, float y)
        {
            return (float)System.Math.Pow(x, y);
        }

        // BLAST expectation only (deterministic part) at horizontal
        // distance r from the epicenter, burst at height h.
        public static float ExpectedDamage(float lethalR, float casualtyR,
            float casualtyDmg, float maxDmg, float burstH, bool purePressure, float r)
        {
            var s = MathF.Sqrt(r * r + burstH * burstH);
            if (s < MinSlantM)
                s = MinSlantM;
            if (purePressure && s > casualtyR)
                return 0f;
            float d;
            if (s < lethalR)
            {
                var m = NearExponent(maxDmg, lethalR);
                d = LethalExpected * Pow(lethalR / s, m);
                if (d > maxDmg)
                    d = maxDmg;
            }
            else
            {
                var n = FalloffExponent(lethalR, casualtyR);
                d = casualtyDmg * Pow(casualtyR / s, n);
                if (d > maxDmg)
                    d = maxDmg;
            }
            return d;
        }

        // Frag hit chance at slant range s (~30% at the casualty radius).
        public static float FragHitChance(float casualtyR, float s)
        {
            if (s < MinSlantM)
                s = MinSlantM;
            var k = FragDensity * casualtyR * casualtyR;
            return 1f - (float)System.Math.Exp(-k / (s * s));
        }

        // Burst elevation above the target in degrees (0 = ground level).
        public static float BurstElevationDeg(float burstH, float r)
        {
            return (float)System.Math.Atan2(burstH, r) * 57.29578f;
        }

        // Full resolution. Cover blocks shrapnel below its skyline and
        // scales blast, unless the epicenter is inside the cover.
        public static float ResolveDamage(float lethalR, float casualtyR,
            float casualtyDmg, float maxDmg, float burstH, bool purePressure,
            float craterR, float r, float coverMult, float coverSkylineDeg,
            int blastArmor, ref XorShift rng)
        {
            var insideCover = r <= craterR;
            var blocked = !insideCover
                && BurstElevationDeg(burstH, r) < coverSkylineDeg;
            return ResolveComponents(lethalR, casualtyR, casualtyDmg, maxDmg, burstH,
                purePressure, r, insideCover ? 1f : coverMult, blocked ? 0f : 1f,
                blastArmor, false, ref rng);
        }

        public static float ResolveShadowedDamage(float lethalR, float casualtyR,
            float casualtyDmg, float maxDmg, float burstH, bool purePressure,
            float craterR, float r, float obstructionM, int blastArmor, ref XorShift rng)
        {
            return ResolveExposedDamage(lethalR, casualtyR, casualtyDmg, maxDmg, burstH,
                purePressure, craterR, r, BlastTransmission(obstructionM),
                obstructionM > 0f ? 0f : 1f, blastArmor, false, ref rng);
        }

        public static float BlastTransmission(float obstructionM)
        {
            var shadow = System.Math.Min(1f, System.Math.Max(0f, obstructionM / FullShadowDepthM));
            return 1f - (1f - FullShadowBlastMultiplier) * shadow;
        }

        public static float ResolveExposedDamage(float lethalR, float casualtyR,
            float casualtyDmg, float maxDmg, float burstH, bool purePressure,
            float craterR, float r, float blastMultiplier, float fragmentExposure,
            int blastArmor, bool exposedFrontArmor, ref XorShift rng)
        {
            var insideCrater = r <= craterR;
            return ResolveComponents(lethalR, casualtyR, casualtyDmg, maxDmg, burstH,
                purePressure, r, insideCrater ? 1f : blastMultiplier,
                insideCrater ? 1f : fragmentExposure, blastArmor,
                !insideCrater && exposedFrontArmor, ref rng);
        }

        static float ResolveComponents(float lethalR, float casualtyR, float casualtyDmg,
            float maxDmg, float burstH, bool purePressure, float r, float blastMultiplier,
            float fragmentExposure, int blastArmor, bool exposedFrontArmor, ref XorShift rng)
        {
            var e = ExpectedDamage(lethalR, casualtyR, casualtyDmg, maxDmg,
                burstH, purePressure, r) * blastMultiplier;
            var blast = (e + 2f * blastArmor) * (0.5f + rng.NextUnit()) - blastArmor;
            var frag = 0f;
            var fragRoll = rng.NextUnit();
            if (fragmentExposure > 0f && !purePressure && fragRoll < fragmentExposure *
                FragHitChance(casualtyR, MathF.Sqrt(r * r + burstH * burstH)))
            {
                frag = FragDamage - blastArmor;
                if (frag < 0f)
                    frag = 0f;
            }
            var total = blast + frag;
            if (exposedFrontArmor)
                total = ApplyFrontArmor(total, ref rng);
            if (total < 1f)
                total = 1f;
            return total;
        }

        static float ApplyFrontArmor(float damage, ref XorShift rng)
        {
            var reduction = BodyArmor.FrontalArmorMin
                + (BodyArmor.FrontalArmorMax - BodyArmor.FrontalArmorMin) * rng.NextUnit();
            return damage * (1f - reduction);
        }
    }
}
