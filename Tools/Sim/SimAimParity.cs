using System;
using OCP;
using Sim.Core;

// ADR-001 Q1 aim slice: the integer Box-Muller disperser, Acklam sigma
// calibration, and aim normalization must reproduce DirectAim within
// tight bounds on scripted fixtures, with equal seeds producing equal
// streams. Twin determinism of the integer side is asserted too.
internal static class SimAimParity
{
    internal static int Run()
    {
        int failures = 0;
        failures += SigmaSweep();
        failures += DisperseTwin();
        failures += Normalize();
        failures += EndToEnd();
        failures += Twin();
        Console.WriteLine(failures == 0 ? "SIMAIM OK" : "SIMAIM FAILURES: " + failures);
        return failures;
    }

    private static long Q(double v)
    {
        return (long)Math.Round(v * 1073741824.0);
    }

    private static long Um(float m)
    {
        return (long)Math.Round((double)m * 1000000.0);
    }

    private static int Fail(string msg)
    {
        Console.WriteLine("  [FAIL] " + msg);
        return 1;
    }

    private static int SigmaSweep()
    {
        // Designer accuracies live at or below 0.5 (Pulse Rifle 0.284):
        // assert 1e-6 there. Above, Acklam's central denominator
        // near-vanishes (D(0.474) ~= 0.003 after O(150) cancellation),
        // so Q30 floor ulps cost ~1e-5 relative; aim impact stays under
        // 5 um, inside the end-to-end budget below.
        double[] accs = { 0.02, 0.05, 0.1, 0.284089744, 0.5 };
        double worst = 0;
        foreach (double a in accs)
        {
            float fs = DirectAim.SigmaFromAccuracy((float)a);
            double s = SimDirectAim.SigmaQ30(Q(a)) / 1073741824.0;
            double rel = Math.Abs(s - fs) / fs;
            if (rel > worst)
                worst = rel;
            Console.WriteLine("  [info] sigma acc=" + a + " float=" + fs.ToString("G9")
                + " int=" + s.ToString("G9") + " rel=" + rel.ToString("G2"));
        }
        if (worst > 1e-6)
            return Fail("sigma diverges");
        double[] tailAccs = { 0.9, 0.99, 0.999 };
        foreach (double a in tailAccs)
        {
            float fs = DirectAim.SigmaFromAccuracy((float)a);
            double s = SimDirectAim.SigmaQ30(Q(a)) / 1073741824.0;
            double rel = Math.Abs(s - fs) / fs;
            Console.WriteLine("  [info] sigma tail acc=" + a + " rel=" + rel.ToString("G2"));
            if (rel > 5e-5)
                return Fail("sigma tail diverges");
        }
        // Edge rails mirror exactly.
        if (SimDirectAim.SigmaQ30(Q(1.0)) != 0)
            return Fail("sigma(1) not zero");
        if (SimDirectAim.SigmaQ30(Q(0.0)) != (100L << 30))
            return Fail("sigma(0) not 100 rad");
        if (Math.Abs(DirectAim.SigmaFromAccuracy(1f)) > 0
            || Math.Abs(DirectAim.SigmaFromAccuracy(0f) - 100f) > 0)
            return Fail("float sigma rails moved");
        // acc = 0.999999 is report-only: 1-p spans ~260 Q30 ulps, so the
        // float32 and Q30 input quantizations are different probabilities
        // and no fixed-point port can agree past ~1e-3 there.
        {
            float fs = DirectAim.SigmaFromAccuracy(0.999999f);
            double s = SimDirectAim.SigmaQ30(Q(0.999999)) / 1073741824.0;
            double rel = Math.Abs(s - fs) / fs;
            Console.WriteLine("  [info] sigma acc=0.999999 float=" + fs.ToString("G9")
                + " int=" + s.ToString("G9") + " rel=" + rel.ToString("G2") + " (report only)");
            if (rel > 5e-3)
                return Fail("sigma deep tail diverges");
        }
        return 0;
    }

    private struct Geo
    {
        public string tag;
        public float ox, oy, oz, tx, ty, tz;
    }

    private static int DisperseTwin()
    {
        var geos = new Geo[]
        {
            new Geo { tag = "level 60m", ox = 0f, oy = 1.5f, oz = 60f, tx = 0f, ty = 1f, tz = 50f },
            new Geo { tag = "elevated 3d", ox = 0f, oy = 1.5f, oz = 60f, tx = 5f, ty = 4f, tz = 50f },
            new Geo { tag = "steep", ox = 10f, oy = 1.5f, oz = 50f, tx = 10.05f, ty = 48f, tz = 50.02f },
            new Geo { tag = "far 500m", ox = 0f, oy = 1.5f, oz = 500f, tx = 0f, ty = 1f, tz = 0f },
        };
        double[] sigmas = { 0.0014, 0.014 };
        foreach (var g in geos)
        {
            foreach (double sig in sigmas)
            {
                var frng = new XorShift(1234u);
                var srng = new SimXorShift(1234u);
                long sigmaQ = (long)Math.Round(sig * 1073741824.0);
                const int trials = 2000;
                double worstMm = 0, sumMm = 0;
                double[] gaps = new double[trials];
                for (int i = 0; i < trials; i++)
                {
                    float ax, ay, az;
                    DirectAim.DisperseAim(ref frng,
                        g.ox, g.oy, g.oz, g.tx, g.ty, g.tz, (float)sig,
                        out ax, out ay, out az);
                    long ix, iy, iz;
                    SimDirectAim.DisperseAimUm(ref srng,
                        Um(g.ox), Um(g.oy), Um(g.oz), Um(g.tx), Um(g.ty), Um(g.tz),
                        sigmaQ, out ix, out iy, out iz);
                    double gapMm = (Math.Abs(ax - ix / 1000000.0)
                        + Math.Abs(ay - iy / 1000000.0)
                        + Math.Abs(az - iz / 1000000.0)) * 1000.0 / 3.0;
                    gaps[i] = gapMm;
                    sumMm += gapMm;
                    if (gapMm > worstMm)
                        worstMm = gapMm;
                }
                Array.Sort(gaps);
                double p999 = gaps[(int)(trials * 0.999)];
                Console.WriteLine("  [info] disperse " + g.tag + " sig=" + sig
                    + " mean=" + (sumMm / trials).ToString("F4") + "mm worst="
                    + worstMm.ToString("F3") + "mm p99.9=" + p999.ToString("F3") + "mm");
                // Float r1 rounding amplifies in the deep Box-Muller tail,
                // so the worst single shot may trail the bulk by 100x;
                // the bulk (p99.9) must stay sub-millimeter.
                if (p999 > 1.0 || sumMm / trials > 0.05)
                    return Fail("disperse diverges " + g.tag);
            }
        }
        // Degenerate and perfect-aim shortcuts are exact on both sides.
        {
            var frng = new XorShift(7u);
            var srng = new SimXorShift(7u);
            float ax, ay, az;
            DirectAim.DisperseAim(ref frng, 1f, 2f, 3f, 1f, 2f, 3f, 0.001f,
                out ax, out ay, out az);
            long ix, iy, iz;
            SimDirectAim.DisperseAimUm(ref srng, Um(1f), Um(2f), Um(3f),
                Um(1f), Um(2f), Um(3f), Q(0.001), out ix, out iy, out iz);
            if (ax != 1f || ay != 2f || az != 3f || ix != 1000000L || iy != 2000000L || iz != 3000000L)
                return Fail("degenerate aim not exact");
        }
        {
            var frng = new XorShift(7u);
            var srng = new SimXorShift(7u);
            float ax, ay, az;
            DirectAim.DisperseAim(ref frng, 0f, 1.5f, 60f, 0f, 1f, 50f, 0f,
                out ax, out ay, out az);
            long ix, iy, iz;
            SimDirectAim.DisperseAimUm(ref srng, 0L, 1500000L, 60000000L,
                0L, 1000000L, 50000000L, 0L, out ix, out iy, out iz);
            if (ax != 0f || ay != 1f || az != 50f
                || ix != 0L || iy != 1000000L || iz != 50000000L)
                return Fail("zero-sigma aim not exact");
        }
        return 0;
    }

    private static int Normalize()
    {
        float[][] vecs = {
            new float[] { 3f, 4f, 0f },
            new float[] { 0f, 0f, 0f },
            new float[] { -2f, 5f, -9f },
            new float[] { 0.004f, 0f, 0f },
            new float[] { 0f, 0f, -12000f },
        };
        foreach (var v in vecs)
        {
            float dx, dy, dz;
            DirectFire.AimDirection(v[0], v[1], v[2], 0f, 0f, 0f, out dx, out dy, out dz);
            long ix, iy, iz;
            SimDirectAim.AimDirectionQ30(Um(v[0]), Um(v[1]), Um(v[2]), 0L, 0L, 0L,
                out ix, out iy, out iz);
            double gap = Math.Abs(dx - ix / 1073741824.0)
                + Math.Abs(dy - iy / 1073741824.0)
                + Math.Abs(dz - iz / 1073741824.0);
            Console.WriteLine("  [info] normalize (" + v[0] + "," + v[1] + "," + v[2]
                + ") gap=" + gap.ToString("G2"));
            if (gap > 1e-6)
                return Fail("normalize diverges");
        }
        // Sub-micron offsets round to zero micrometers: the integer side
        // takes the degenerate +Z default while float still resolves -X.
        // Unrepresentable input, documented, not a logic flip.
        {
            long ix, iy, iz;
            SimDirectAim.AimDirectionQ30(0L, 0L, 0L, 0L, 0L, 0L, out ix, out iy, out iz);
            if (ix != 0 || iy != 0 || iz != 1073741824L)
                return Fail("normalize degenerate not +Z");
        }
        return 0;
    }

    private static int EndToEnd()
    {
        // Float-calibrated sigma converted to Q30 vs fully integer sigma:
        // the calibration rounding must vanish in the dispersed means.
        double acc = 0.284089744;
        float fsig = DirectAim.SigmaFromAccuracy((float)acc);
        long isig = SimDirectAim.SigmaQ30(Q(acc));
        var frng = new XorShift(1234u);
        var srng = new SimXorShift(1234u);
        double fsum = 0, ssum = 0;
        const int trials = 2000;
        for (int i = 0; i < trials; i++)
        {
            float ax, ay, az;
            DirectAim.DisperseAim(ref frng, 0f, 1.5f, 60f, 0f, 1f, 50f, fsig,
                out ax, out ay, out az);
            long ix, iy, iz;
            SimDirectAim.DisperseAimUm(ref srng, 0L, 1500000L, 60000000L,
                0L, 1000000L, 50000000L, isig, out ix, out iy, out iz);
            fsum += ax + ay + az;
            ssum += (ix + iy + iz) / 1000000.0;
        }
        double gapMm = Math.Abs(fsum - ssum) / trials * 1000.0 / 3.0;
        Console.WriteLine("  [info] end-to-end mean gap=" + gapMm.ToString("F4") + "mm");
        if (gapMm > 0.05)
            return Fail("end-to-end means diverge");
        return 0;
    }

    private static int Twin()
    {
        var a = new SimXorShift(99u);
        var b = new SimXorShift(99u);
        for (int i = 0; i < 100; i++)
        {
            long ax, ay, az, bx, by, bz;
            SimDirectAim.DisperseAimUm(ref a, 0L, 1500000L, 60000000L,
                5000000L, 4000000L, 50000000L, Q(0.0014), out ax, out ay, out az);
            SimDirectAim.DisperseAimUm(ref b, 0L, 1500000L, 60000000L,
                5000000L, 4000000L, 50000000L, Q(0.0014), out bx, out by, out bz);
            if (ax != bx || ay != by || az != bz)
                return Fail("integer twin not repeatable");
        }
        Console.WriteLine("  [info] twin repeatable over 100 shots");
        return 0;
    }
}
