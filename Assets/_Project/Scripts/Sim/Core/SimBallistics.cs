using System;

namespace Sim.Core
{
    // Fixed-point ballistics (ADR-001 Q1: firing converges in integer
    // math). Positions are micrometers, velocities micrometers per second,
    // time is milliseconds; all intermediates are 64-bit with checked
    // narrowing at the documented bounds (muzzle velocity at most
    // 900 m/s, drag at most 1e-3/m). The integrator mirrors the float
    // Ballistics.Step equation (point mass, gravity plus quadratic drag,
    // semi-implicit Euler at a fixed 20 ms step) with per-axis residuals
    // in the AdvanceAxis idiom, so truncation cannot accumulate into a
    // drift. Drag enters as Q30 per-meter; the float-to-fixed boundary
    // converts once per shot. Q20 was measured first: its conversion
    // rounding (+0.07 percent at 1e-4 drag) is a sustained bias that
    // integrates to most of a 0.77 m gap over a 24 s flight; Q30 keeps
    // the conversion error under 1e-9 relative.
    public struct ShellState
    {
        public long X, Y, Z;
        public long VX, VY, VZ;
        public long RX, RY, RZ;
    }

    public static class SimBallistics
    {
        public const long GravityUmS2 = 9810000L;
        public const int StepMs = 20;
        public const long MaxSpeedUmS = 900000000L;
        public const int DragQBits = 30;

        // Per-meter drag in Q30. Equal float inputs convert equally.
        public static long DragQ(float drag)
        {
            return (long)Math.Round((double)drag * 1073741824.0);
        }

        // CORDIC arctangent table in microdegrees, atan(2^-i), hardcoded:
        // runtime Math.Atan is not guaranteed bitwise across platforms,
        // so the table is baked in (generated once, pasted as literals).
        // Iterations 27-29 round to zero and are skipped.
        static readonly long[] CordicAtan = new long[]
        {
            45000000L, 26565051L, 14036243L, 7125016L, 3576334L,
            1789911L, 895174L, 447614L, 223811L, 111906L,
            55953L, 27976L, 13988L, 6994L, 3497L,
            1749L, 874L, 437L, 219L, 109L,
            55L, 27L, 14L, 7L, 3L,
            2L, 1L
        };

        // CORDIC gain compensation 1/K in Q30, hardcoded like the table.
        const long CordicGainQ30 = 652032874L;

        // Sine and cosine of a microdegree angle in Q30, by integer
        // CORDIC rotation. Converges for |angle| <= 99.7 degrees; the
        // solver only asks for +-90. Bit-exact on every platform.
        public static void SinCosQ30(long microdeg, out long sin, out long cos)
        {
            long x = CordicGainQ30;
            long y = 0;
            long z = microdeg;
            for (int i = 0; i < 27; i++)
            {
                long xs = x >> i;
                long ys = y >> i;
                long nx, ny;
                if (z >= 0)
                {
                    nx = x - ys;
                    ny = y + xs;
                    z -= CordicAtan[i];
                }
                else
                {
                    nx = x + ys;
                    ny = y - xs;
                    z += CordicAtan[i];
                }
                x = nx;
                y = ny;
            }
            sin = y;
            cos = x;
        }

        // Integer atan2(y, x) in microdegrees, CORDIC vectoring mode with
        // the same hardcoded table. Mirrors Math.Atan2 argument order and
        // its (-180, 180] degree principal range (atan2(0, 0) is 0).
        // Inputs stay well clear of 64-bit overflow at map scales.
        public static long Atan2Udeg(long ey, long ex)
        {
            if (ex == 0 && ey == 0)
                return 0;
            long x = ex;
            long y = ey;
            long off = 0;
            if (x < 0)
            {
                x = -x;
                y = -y;
                off = ey >= 0 ? 180000000L : -180000000L;
            }
            long ang = 0;
            for (int i = 0; i < 27; i++)
            {
                long xs = x >> i;
                long ys = y >> i;
                long nx, ny;
                if (y > 0)
                {
                    nx = x + ys;
                    ny = y - xs;
                    ang += CordicAtan[i];
                }
                else
                {
                    nx = x - ys;
                    ny = y + xs;
                    ang -= CordicAtan[i];
                }
                x = nx;
                y = ny;
            }
            long r = ang + off;
            if (r > 180000000L)
                r -= 360000000L;
            else if (r <= -180000000L)
                r += 360000000L;
            return r;
        }

        // Exact integer floor square root (Newton from a bit-length
        // start). Deterministic on every platform by construction.
        public static ulong ISqrt(ulong v)
        {
            if (v < 2)
                return v;
            int shift = 0;
            ulong t = v;
            while (t > 0)
            {
                t >>= 2;
                shift++;
            }
            ulong x = 1UL << shift;
            while (true)
            {
                ulong y = (x + v / x) >> 1;
                if (y >= x)
                    return x;
                x = y;
            }
        }

        public static ShellState Step(ShellState s, long dragQ)
        {
            long squares = checked(s.VX * s.VX + s.VY * s.VY + s.VZ * s.VZ);
            long speed = (long)ISqrt((ulong)squares);
            ShellState n;
            n.VX = s.VX - DragKick(dragQ, speed, s.VX);
            n.VY = s.VY - DragKick(dragQ, speed, s.VY) - GravityUmS2 * StepMs / 1000;
            n.VZ = s.VZ - DragKick(dragQ, speed, s.VZ);
            n.X = s.X + Advance(n.VX, s.RX, out n.RX);
            n.Y = s.Y + Advance(n.VY, s.RY, out n.RY);
            n.Z = s.Z + Advance(n.VZ, s.RZ, out n.RZ);
            return n;
        }

        // Quadratic-drag velocity kick for one 20 ms step, in um/s:
        // drag * speed * v * dt with dt folded in. Computed as
        // dragQ*speed*v*20 / (2^30 * 1e9) in three checked stages;
        // every intermediate stays under 4.2e18 inside the documented
        // speed and drag bounds. Truncation follows C# rules and is
        // platform-independent.
        internal static long DragKick(long dragQ, long speed, long v)
        {
            long a = (dragQ * speed) >> 22;
            long b = checked(a * v);
            long c = checked(b * StepMs);
            return c / 256000000000L;
        }

        // Position advance for one step with residual carry: the exact
        // advance v*20/1000 micrometers splits into a truncated move and
        // a carried remainder, so rounding cannot accumulate.
        internal static long Advance(long v, long residual, out long next)
        {
            long acc = checked(v * StepMs + residual);
            long move = acc / 1000;
            next = acc % 1000;
            return move;
        }

        // Simulates until y drops to groundY. Returns flight time in
        // milliseconds; impact point in ix/iz (rounded crossing
        // interpolation of the crossing step).
        public static long TimeToImpact(long ox, long oy, long oz,
            long vx, long vy, long vz, long dragQ, long groundY,
            out long ix, out long iz)
        {
            var cur = new ShellState();
            cur.X = ox;
            cur.Y = oy;
            cur.Z = oz;
            cur.VX = vx;
            cur.VY = vy;
            cur.VZ = vz;
            long t = 0;
            ix = ox;
            iz = oz;
            for (var i = 0; i < 20000; i++)
            {
                ShellState next = Step(cur, dragQ);
                t += StepMs;
                if (next.Y <= groundY && cur.Y > groundY)
                {
                    long num = cur.Y - groundY;
                    long den = cur.Y - next.Y;
                    ix = cur.X + Ratio(next.X - cur.X, num, den);
                    iz = cur.Z + Ratio(next.Z - cur.Z, num, den);
                    return t;
                }
                cur = next;
            }
            ix = cur.X;
            iz = cur.Z;
            return t;
        }

        internal static long Ratio(long delta, long num, long den)
        {
            long q = checked(delta * num);
            if (q >= 0)
                return (q + den / 2) / den;
            return (q - den / 2) / den;
        }

        // Range along a Q30 azimuth in micrometers, computed through
        // millimeters so a 10 km shot never overflows 64 bits.
        internal static long AlongUm(long dxUm, long dzUm, long azx, long azz)
        {
            long alongMm = ((dxUm / 1000) * azx + (dzUm / 1000) * azz) >> 30;
            return alongMm * 1000;
        }

        // Integer launch solver: picks a launch velocity of the given
        // speed that lands nearest the target, mirroring the float
        // SolveLaunch structure (2-degree bracket scan, 14 bisections).
        // Angles run in microdegrees with CORDIC sine/cosine; the azimuth
        // is an exact integer direction cosine, so no atan2 is needed.
        public static void SolveLaunch(long ox, long oy, long oz,
            long tx, long tz, long groundY, long speed, long dragQ,
            out long vx, out long vy, out long vz)
        {
            long dxm = (tx - ox) / 1000;
            long dzm = (tz - oz) / 1000;
            long distm = (long)ISqrt(checked((ulong)(dxm * dxm + dzm * dzm)));
            long azx = 1L << 30;
            long azz = 0;
            if (distm > 0)
            {
                azx = (dxm << 30) / distm;
                azz = (dzm << 30) / distm;
            }
            long dist = distm * 1000;
            vx = 0;
            vy = 0;
            vz = 0;
            long best = long.MaxValue;
            long previousRange = 0;
            for (long mdeg = -90000000L; mdeg <= 90000000L; mdeg += 2000000L)
            {
                long s, c;
                SinCosQ30(mdeg, out s, out c);
                long cx = (speed * c) >> 30;
                long cy = (speed * s) >> 30;
                long wx = (cx * azx) >> 30;
                long wz = (cx * azz) >> 30;
                long ix, iz;
                TimeToImpact(ox, oy, oz, wx, cy, wz, dragQ, groundY, out ix, out iz);
                long along = AlongUm(ix - ox, iz - oz, azx, azz);
                if (mdeg > -90000000L && previousRange < dist && along >= dist)
                {
                    long low = mdeg - 2000000L;
                    long high = mdeg;
                    for (int i = 0; i < 14; i++)
                    {
                        long mid = (low + high) / 2;
                        long ms, mc;
                        SinCosQ30(mid, out ms, out mc);
                        long mcx = (speed * mc) >> 30;
                        vx = (mcx * azx) >> 30;
                        vy = (speed * ms) >> 30;
                        vz = (mcx * azz) >> 30;
                        TimeToImpact(ox, oy, oz, vx, vy, vz, dragQ, groundY, out ix, out iz);
                        along = AlongUm(ix - ox, iz - oz, azx, azz);
                        if (along < dist)
                            low = (low + high) / 2;
                        else
                            high = (low + high) / 2;
                    }
                    return;
                }
                previousRange = along;
                long exm = (ix - tx) / 1000;
                long ezm = (iz - tz) / 1000;
                long miss = checked(exm * exm + ezm * ezm);
                if (miss < best)
                {
                    best = miss;
                    vx = wx;
                    vy = cy;
                    vz = wz;
                }
            }
        }
    }
}
