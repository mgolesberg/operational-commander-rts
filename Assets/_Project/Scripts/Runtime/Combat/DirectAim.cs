// Direct-weapon AIM: where each shot is pointed before DirectFire resolves
// the ray. Pure C# like DirectFire.cs. Model: the aim point is Gaussian in
// the two axes perpendicular to the shot, with angular sigma calibrated so
// that at the reference distance the 1m x 1m center box is hit with the
// specified probability. Because the error is ANGULAR, big or
// close targets are naturally easier to hit and accuracy matters less up
// close — no extra rules needed. The Gaussian has no hard cone edge; ±3
// sigma holds 99.7% of shots (Pulse Rifle: sigma ~0.0014 rad, so a ~0.24
// degree cone). C# 9 only (Unity 6).
using System;

namespace OCP
{
    public static class DirectAim
    {
        public const float ReferenceRangeM = 500f;

        // Calibrate once per weapon type and cache the sigma. Uses
        // Acklam's approximation of the normal quantile, ~20 flops at load.
        // sigma = 0.5 / (range * PhiInverse((1 + sqrt(acc)) / 2)).
        public static float SigmaFromAccuracy(float accuracy, float referenceRangeM = ReferenceRangeM)
        {
            if (accuracy >= 1f)
                return 0f; // perfect aim
            if (accuracy <= 0f)
                return 100f; // effectively never aimed (ray still resolved)
            if (accuracy > 1f - 1e-9f)
                accuracy = 1f - 1e-9f;
            var p = (1f + MathF.Sqrt(accuracy)) * 0.5f;
            return 0.5f / (referenceRangeM * PhiInverse(p));
        }

        // One shot: disperses the aim point around the target center.
        // Cost: ~1 sqrt + log + sin/cos (single Box-Muller pair). Reads two
        // RNG rolls.
        public static void DisperseAim(
            ref XorShift rng,
            float ox, float oy, float oz,
            float tx, float ty, float tz,
            float sigmaRadians,
            out float ax, out float ay, out float az)
        {
            var fx = tx - ox;
            var fy = ty - oy;
            var fz = tz - oz;
            var dist = MathF.Sqrt(fx * fx + fy * fy + fz * fz);
            if (dist <= 1e-6f)
            {
                ax = tx;
                ay = ty;
                az = tz;
                return;
            }
            fx /= dist;
            fy /= dist;
            fz /= dist;
            // Orthonormal basis perpendicular to the shot.
            float hx = 0f, hy = 1f, hz = 0f;
            if (fy > 0.99f || fy < -0.99f)
            {
                hx = 1f;
                hy = 0f;
                hz = 0f;
            }
            var ux = fy * hz - fz * hy;
            var uy = fz * hx - fx * hz;
            var uz = fx * hy - fy * hx;
            var ulen = MathF.Sqrt(ux * ux + uy * uy + uz * uz);
            ux /= ulen;
            uy /= ulen;
            uz /= ulen;
            var vx = fy * uz - fz * uy;
            var vy = fz * ux - fx * uz;
            var vz = fx * uy - fy * ux;
            // Box-Muller pair scaled by angle * distance.
            var r1 = 1f - rng.NextUnit(); // (0, 1]
            var r2 = rng.NextUnit(); // [0, 1)
            var mag = sigmaRadians * MathF.Sqrt(-2f * MathF.Log(r1)) * dist;
            var ang = 6.2831853f * r2;
            var offU = mag * MathF.Cos(ang);
            var offV = mag * MathF.Sin(ang);
            ax = tx + ux * offU + vx * offV;
            ay = ty + uy * offU + vy * offV;
            az = tz + uz * offU + vz * offV;
        }

        // Standard normal CDF via Abramowitz-Stegun 7.1.26 (|err| <= 1.5e-7).
        // Pairs with PhiInverse: Phi(PhiInverse(p)) == p. Powers the
        // designer-facing hit-chance readout, never the per-shot path.
        public static float Phi(float x)
        {
            var z = x * 0.70710678f;
            var sign = z < 0f ? -1f : 1f;
            var ax = z < 0f ? -z : z;
            var t = 1f / (1f + 0.3275911f * ax);
            var erf = 1f - (((((1.061405429f * t - 1.453152027f) * t)
                + 1.421413741f) * t - 0.284496736f) * t + 0.254829592f)
                * t * MathF.Exp(-ax * ax);
            return 0.5f * (1f + sign * erf);
        }

        // Peter J. Acklam's approximation of the normal quantile function.
        // Public so WeaponStats can invert the hit probability the same way.
        public static float PhiInverse(float p)
        {
            const float plow = 0.02425f;
            const float phigh = 1f - 0.02425f;
            float q, r;
            // The tail polynomial returns a negative value by construction:
            // lower tail keeps it, upper tail negates it.
            if (p < plow)
            {
                q = MathF.Sqrt(-2f * MathF.Log(p));
                return PolyTail(q);
            }
            if (p > phigh)
            {
                q = MathF.Sqrt(-2f * MathF.Log(1f - p));
                return -PolyTail(q);
            }
            q = p - 0.5f;
            r = q * q;
            return ((((((-3.969683028665376e+01f * r + 2.209460984245205e+02f) * r
                - 2.759285104469687e+02f) * r + 1.383577518672690e+02f) * r
                - 3.066479806614716e+01f) * r + 2.506628277459239e+00f) * q)
                / (((((-5.447609879822406e+01f * r + 1.615858368580409e+02f) * r
                - 1.556989798598866e+02f) * r + 6.680131188771972e+01f) * r
                - 1.328068155288572e+01f) * r + 1f);
        }

        static float PolyTail(float q)
        {
            return (((((-7.784894002430293e-03f * q - 3.223964580411365e-01f) * q
                - 2.400758277161838e+00f) * q - 2.549732539343734e+00f) * q
                + 4.374664141464968e+00f) * q + 2.938163982698783e+00f)
                / ((((7.784695709041462e-03f * q + 3.224671290700398e-01f) * q
                + 2.445134137142996e+00f) * q + 3.754408661907416e+00f) * q + 1f);
        }
    }
}
