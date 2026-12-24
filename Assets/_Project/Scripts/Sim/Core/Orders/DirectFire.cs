using System;

namespace OCP
{
    public enum DirectFireDomain : byte { Infantry, Vehicle, Shrapnel, Aircraft }

    // Facing + frontal armor, parallel to bodies[] by index. Deliberately
    // NOT folded into CombatBody: that struct is scanned for every body
    // each shot tests, while armor is read only when a shot HITS, so
    // misses pay nothing. Zero-initialized = unarmored (skipped).
    // Facing is stored as components (not yaw) so hits cost no trig.
    public struct BodyArmor
    {
        public const float FrontalArmorMin = 0.5f;
        public const float FrontalArmorMax = 0.9f;
        public float fx; // unit facing x (sin of yaw)
        public float fz; // unit facing z (cos of yaw)
        public float minReduction; // fraction of damage, e.g. 0.25 (not HP)
        public float maxReduction; // fraction of damage, e.g. 0.50, >= min
        public int directArmor; // flat milli-HP points subtracted from every direct hit (all units)
        public int blastArmor; // stored for F-003 overpressure; not resolved here
        public int resistedWeaponId;
        public int damageReduction;

        public int ResistanceTo(int weaponId)
        {
            return weaponId != 0 && weaponId == resistedWeaponId ? damageReduction : 0;
        }

        public static BodyArmor FromYaw(float yaw, float minReduction, float maxReduction)
        {
            BodyArmor armor = default(BodyArmor);
            armor.fx = MathF.Sin(yaw);
            armor.fz = MathF.Cos(yaw);
            armor.minReduction = minReduction;
            armor.maxReduction = maxReduction;
            armor.directArmor = 0; // filled by the caller (Simulation gameplay phases)
            armor.blastArmor = 0;
            return armor;
        }
    }

    public struct DirectShot
    {
        public float ox;
        public float oy;
        public float oz; // muzzle
        public float dx;
        public float dy;
        public float dz; // NORMALIZED aim direction (see AimDirection)
        public float maxDistance; // weapon maximum_range_m (or +inf)
        public int baseDamage; // weapon damage_per_hit in milli-HP
        public int excludeIndex; // firer's own body index (-1 = none)
        public int weaponId;
        public DirectFireDomain domain; // tracer color only
    }

    // Deterministic allocation-free RNG (xorshift32). One roll per shot
    // plus one per frontal-armor hit, all consumed in shot order, so
    // replays are bit-exact. In-stream outputs are clean, but fresh
    // sequential seeds correlate badly: derive every stream via MixSeed.
    public struct XorShift
    {
        uint state;

        public XorShift(uint seed)
        {
            state = seed != 0 ? seed : 1u;
        }

        // Integer mixer (MurmurHash3 fmix32): turns sequential stream ids
        // into decorrelated seeds. A permutation, so distinct inputs stay
        // distinct. Same input = same seed = same stream, always.
        public static uint MixSeed(uint seed)
        {
            var z = seed + 0x9E3779B9u;
            z = (z ^ (z >> 15)) * 0x85EBCA6Bu;
            z = (z ^ (z >> 13)) * 0xC2B2AE35u;
            return z ^ (z >> 16);
        }

        public float NextUnit()
        {
            var x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return (x >> 8) * 5.9604645e-8f; // / 2^24
        }
    }

    public interface IShotOcclusion
    {
        float MaximumElevationM { get; }

        // Return the first terrain contact within the supplied interval, or +infinity.
        float FirstBlocker(DirectShot shot, float limit);
    }

    public static partial class DirectFire
    {
        // shots * bodies at or below this resolves brute force; above it the
        // grid wins. Calibrated by benchmark: grid build ~0.19ms vs brute
        // ~28us/shot at 3020 bodies, so crossover sits near 7 shots (~21000).
        public const long BruteThreshold = 20000;
        public const float MaxRayDistanceM = 10000f;
        // Absolute sky ceiling for direct-fire rays (D-017 revisit: aircraft
        // now fly at up to 4000 m, above the old terrain-plus-500 m cap).
        // Authored terrain relief is meters-scale, so 4000 m stays above
        // every map's peaks.
        public const float SkyCeilingM = 4000f;

        // High ground (AoE2 style): the higher unit deals +25% and takes
        // -25%. One comparison serves both directions: it feeds the shot's
        // elevationMultiplier, so the uphill shooter gets 1.25 and the
        // downhill reply gets 0.75. Threshold is a starting guess: tune it.
        // Reverse-slope exception: a unit holding a fresh crest (see
        // Simulation's combat memory) keeps neither benefit while debuffed, so charging
        // over a hilltop never ambushes the reverse slope below for free.
        public const float HighGroundThresholdM = 2f;

        // Frontal arc is +-60 degrees off the facing: a hit counts as
        // frontal when dot(normalized victim->muzzle, facing) exceeds
        // cos(60). Compared against the cosine so hits cost no trig.
        public const float FrontalDot = 0.5f;

        public static float ElevationMultiplier(float shooterY, float targetY)
        {
            return ElevationMultiplier(shooterY, targetY, false, false);
        }

        // Crest flags strip only the debuffed unit's own high-ground
        // benefits: a crested shooter above its target deals 1.0 instead
        // of 1.25, and a crested target above its shooter is hit for 1.0
        // instead of 0.75. Downhill penalties are not benefits, so a
        // crested unit shooting uphill still eats the 0.75.
        public static float ElevationMultiplier(
            float shooterY, float targetY, bool shooterCrested, bool targetCrested)
        {
            var dh = shooterY - targetY;
            if (dh >= HighGroundThresholdM)
                return shooterCrested ? 1f : 1.25f;
            if (dh <= -HighGroundThresholdM)
                return targetCrested ? 1f : 0.75f;
            return 1f;
        }

        public static bool IsFrontal(float sx, float sz, float fx, float fz)
        {
            var lenSq = sx * sx + sz * sz;
            if (lenSq < 1e-6f)
                return false;
            var inv = 1f / MathF.Sqrt(lenSq);
            return (sx * inv) * fx + (sz * inv) * fz > FrontalDot;
        }
    }
}
