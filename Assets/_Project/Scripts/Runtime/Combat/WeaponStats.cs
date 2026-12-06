// Derived weapon stats for the command-window card. Pure C# like the
// rest of the combat math. DPS treats the U(0.5, 1.5) damage roll at its
// mean of 1.0, so nominal DPS equals expected damage per second before
// accuracy. The 90% range is solved for the 1m^2 reference box: the range
// R where a shot lands in the box with the given probability under the
// angular Gaussian (sqrt2 cancels, leaving R = halfBox / (sigma * q)).
using System;

namespace OCP
{
    public static class WeaponStats
    {
        public static float Dps(float damagePerHit, float secondsPerShot)
        {
            if (secondsPerShot <= 0f)
                return float.PositiveInfinity;
            return damagePerHit / secondsPerShot;
        }

        public static float ExpectedDps(float dps, float accuracy)
        {
            return dps * accuracy;
        }

        // Hit probability vs a rectangular silhouette (half-width by
        // half-height, meters) at range under the angular Gaussian: the
        // product of the two independent per-axis probabilities. Cylinders
        // match their boxes head-on, so this approximates true ray-vs-body
        // chance for flat-on shots (validated by Monte Carlo). This is the
        // apples-to-apples designer readout: same box, same range.
        public static float HitChanceVsBox(
            float sigmaRadians, float rangeM, float halfWidthM, float halfHeightM)
        {
            if (sigmaRadians <= 0f || rangeM <= 0f)
                return 1f; // perfect aim (or point blank)
            var spread = sigmaRadians * rangeM;
            var px = 2f * DirectAim.Phi(halfWidthM / spread) - 1f;
            var py = 2f * DirectAim.Phi(halfHeightM / spread) - 1f;
            if (px < 0f)
                px = 0f;
            if (py < 0f)
                py = 0f;
            return px * py;
        }

        public static float RangeForBoxHit(float sigmaRadians, float halfBoxM, float probability)
        {
            if (sigmaRadians <= 0f || probability <= 0f)
                return float.PositiveInfinity; // perfect aim (or trivial bar)
            if (probability >= 1f)
                return 0f;
            var q = DirectAim.PhiInverse((1f + MathF.Sqrt(probability)) * 0.5f);
            return halfBoxM / (sigmaRadians * q);
        }
    }
}
