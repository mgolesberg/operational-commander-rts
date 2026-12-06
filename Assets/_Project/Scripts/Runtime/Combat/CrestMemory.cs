// Reverse-slope crest debuff. Each unit owns one (caller-held, like
// FlankMemory): the sim feeds ground height on every move, and when the
// unit has climbed HillProminenceM above its recent low it counts as
// cresting a hill and loses its high-ground benefits for DebuffSeconds.
// Climbing (not local-maximum tests) is the trigger so plateau rims and
// long ramps count the same as sharp peaks; the prominence bar keeps
// flatland bumps from arming it. Pure C#, no allocations; the sim passes
// IsDebuffed into DirectFire.ElevationMultiplier.
using System;

namespace OCP
{
    public sealed class CrestMemory
    {
        // 3x the elevation bonus threshold: real hills, not flatland noise.
        public const float HillProminenceM = 6f;
        public const float DebuffSeconds = 10f;

        float lowWater;
        bool armed;
        float debuffUntil = float.NegativeInfinity;

        public void NoteMove(float groundH, float now)
        {
            if (!armed)
            {
                lowWater = groundH;
                armed = true;
            }
            else if (groundH < lowWater)
            {
                lowWater = groundH;
            }
            else if (groundH - lowWater >= HillProminenceM)
            {
                debuffUntil = now + DebuffSeconds;
                lowWater = groundH;
            }
        }

        public bool IsDebuffed(float now)
        {
            return now < debuffUntil;
        }
    }
}
