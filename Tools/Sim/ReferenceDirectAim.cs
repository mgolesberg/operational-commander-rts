// Float Gaussian reference for headless comparisons and the balance matrix.
using System;

namespace OCP
{
    public static partial class DirectAim
    {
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

    }
}
