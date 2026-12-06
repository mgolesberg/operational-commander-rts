using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    // One instance per match, shared by the team's launchers.
    public sealed class IndirectFireCorrection
    {
        readonly Dictionary<(int team, int target), int> observed = new();

        public float Bonus(int team, int target, bool visible, float perEvent, float cap)
        {
            if (!visible || !observed.TryGetValue((team, target), out var count))
                return 0f;
            return Mathf.Min(Mathf.Clamp01(cap), count * Mathf.Clamp01(perEvent));
        }

        public void Observe(int team, int target, bool visible)
        {
            if (!visible)
                return;
            var key = (team, target);
            observed.TryGetValue(key, out var count);
            observed[key] = count + 1;
        }
    }
}
