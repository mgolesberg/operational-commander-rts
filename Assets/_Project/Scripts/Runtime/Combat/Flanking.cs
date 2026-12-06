// Vehicle flanking memory. Each non-infantry body owns one (infantry
// die too fast for flanking to matter, so they get null instead). It
// remembers the bearings incoming direct-weapon shots arrived from over
// the last FlankWindowSeconds. A new shot arriving more than 60 degrees
// off any remembered bearing is flanked: flat 1.5x damage, including
// 180-degree crossfire (legal but risky: friendlies sit in each other's
// line of fire). Bearings are radians to match unit yaw everywhere else.
// Pure C#, no allocations; state mutates in shot order so replays stay
// bit-exact. Resolve* owns nothing: the caller keeps the memories.
using System;

namespace OCP
{
    public sealed class FlankMemory
    {
        public const float WindowSeconds = 10f;
        public const float MinRad = MathF.PI / 3f; // 60 degrees
        public const float RedundantRad = MathF.PI / 36f; // 5 degrees
        public const float FlankMultiplier = 1.5f;
        const int Capacity = 32;

        readonly float[] times = new float[Capacity];
        readonly float[] bearings = new float[Capacity];
        int count;

        // Non-recording flank check for targeting estimates: would a shot
        // on this bearing be flanked right now? Prunes like RecordAndBonus
        // but records nothing. Deterministic under time-ordered calls.
        public bool WouldFlank(float now, float bearingRad)
        {
            Prune(now);
            for (var i = 0; i < count; i++)
            {
                if (AngDiff(bearingRad, bearings[i]) > MinRad)
                    return true;
            }
            return false;
        }

        // Returns this shot's damage multiplier, then records the shot.
        public float RecordAndBonus(float now, float bearingRad)
        {
            Prune(now);
            var flanked = false;
            for (var i = 0; i < count; i++)
            {
                if (AngDiff(bearingRad, bearings[i]) > MinRad)
                {
                    flanked = true;
                    break;
                }
            }
            if (count >= Capacity)
                EvictRedundant();
            times[count] = now;
            bearings[count] = bearingRad;
            count++;
            return flanked ? FlankMultiplier : 1f;
        }

        // Saturation eviction: drop the oldest bearing that sits within
        // RedundantRad of a newer one (its information survives), or the
        // oldest record when nothing is redundant. Entries stay oldest-
        // first: Prune compacts in order and this shifts left on removal.
        // O(n^2) worst case, but only past 32 shots per 10s per body.
        void EvictRedundant()
        {
            var victim = 0;
            var found = false;
            for (var i = 0; i < count - 1 && !found; i++)
            {
                for (var j = i + 1; j < count; j++)
                {
                    if (AngDiff(bearings[i], bearings[j]) < RedundantRad)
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

        static float AngDiff(float a, float b)
        {
            var diff = a - b;
            if (diff < 0f)
                diff = -diff;
            diff = diff % (MathF.PI * 2f);
            if (diff > MathF.PI)
                diff = MathF.PI * 2f - diff;
            return diff;
        }

        void Prune(float now)
        {
            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                if (now - times[i] > WindowSeconds)
                    continue;
                times[kept] = times[i];
                bearings[kept] = bearings[i];
                kept++;
            }
            count = kept;
        }
    }
}
