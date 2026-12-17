using System;

namespace Sim.Core
{
    public readonly struct IndirectPointMm
    {
        public readonly long X, Y;

        public IndirectPointMm(long x, long y)
        {
            X = x;
            Y = y;
        }
    }

    // The authored indirect-fire arc uses planar positions in millimeters,
    // velocities in millimeters per second, and flight time in milliseconds.
    public static class SimIndirectTrajectory
    {
        const long One = SimFixed.OneQ30;

        public static long RangeMm(IndirectPointMm from, IndirectPointMm to)
        {
            long dx = to.X - from.X;
            long dy = to.Y - from.Y;
            return (long)SimBallistics.ISqrt(checked((ulong)(dx * dx + dy * dy)));
        }

        public static long DurationMs(long rangeMm, long maximumRangeMm, bool highArc, long launchSpeedMmPerSecond = 0)
        {
            long nominalRange = maximumRangeMm > 0 ? maximumRangeMm : 500_000;
            long normalized = SimFixed.RatioQ30(Math.Clamp(rangeMm, 0, nominalRange), nominalRange);
            long duration = 1000 + ((5000 * SimDirectAim.SqrtQ30(normalized)) >> 30);
            if (launchSpeedMmPerSecond > 0)
            {
                // Keep the authored short-range delay and limit average travel speed.
                long travelMs = (Math.Max(0, rangeMm) * 1000 + launchSpeedMmPerSecond - 1) /
                    launchSpeedMmPerSecond;
                duration = Math.Max(duration, travelMs);
            }
            return highArc ? duration * 3 / 2 : duration;
        }

        public static IndirectPointMm Lead(IndirectPointMm origin, IndirectPointMm target,
            IndirectPointMm velocity, long maximumRangeMm, bool highArc, long launchSpeedMmPerSecond = 0)
        {
            var aim = target;
            for (int iteration = 0; iteration < 4; iteration++)
            {
                long duration = DurationMs(RangeMm(origin, aim), maximumRangeMm, highArc, launchSpeedMmPerSecond);
                aim = new IndirectPointMm(target.X + velocity.X * duration / 1000,
                    target.Y + velocity.Y * duration / 1000);
            }
            return aim;
        }

        public static long CepMm(long rangeMm, long maximumRangeMm, long minimumCepMm,
            long maximumCepMm, long exponentQ30, long correctionQ30)
        {
            long fraction = maximumRangeMm > 0
                ? SimFixed.RatioQ30(Math.Clamp(rangeMm, 0, maximumRangeMm), maximumRangeMm)
                : 0;
            long floor = Math.Max(0, minimumCepMm);
            long power = fraction == 0 ? 0 : SimFixed.PowQ30(fraction, Math.Max(One / 100, exponentQ30));
            long uncorrected = floor + ((Math.Max(0, maximumCepMm - floor) * power) >> 30);
            return Math.Max(floor, (uncorrected * (One - Math.Clamp(correctionQ30, 0, One))) >> 30);
        }

        public static IndirectPointMm Scatter(IndirectPointMm origin, IndirectPointMm aim,
            long cepMm, long ovalRatioQ30, ref SimXorShift rng)
        {
            long range = RangeMm(origin, aim);
            long axisX = range > 0 ? SimFixed.RatioQ30(aim.X - origin.X, range) : 0;
            long axisY = range > 0 ? SimFixed.RatioQ30(aim.Y - origin.Y, range) : One;
            long aspect = SimDirectAim.SqrtQ30(Math.Max(One, ovalRatioQ30));
            long angle = 360_000_000 * rng.NextQ30() >> 30;
            if (angle > 180_000_000)
                angle -= 360_000_000;
            SimDirectAim.SinCosFull(angle, out long sin, out long cos);
            long complement = Math.Max(107, One - rng.NextQ30());
            long squaredRadius = SimFixed.RatioQ30(-SimFixed.LnQ30(complement), SimFixed.Ln2Q30);
            long radius = cepMm * SimDirectAim.SqrtQ30(squaredRadius) >> 30;
            long along = ((radius * cos >> 30) * aspect) >> 30;
            long cross = SimFixed.RatioQ30(radius * sin >> 30, aspect);
            return new IndirectPointMm(aim.X + ((axisX * along + axisY * cross) >> 30),
                aim.Y + ((axisY * along - axisX * cross) >> 30));
        }
    }
}
