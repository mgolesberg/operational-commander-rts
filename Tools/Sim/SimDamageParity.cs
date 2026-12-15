using System;
using OCP;
using Sim.Core;

// ADR-001 Q1 fixed-point damage, parity slice: the integer equation must
// reproduce the float ExplosiveDamage equation within tight bounds on the
// same anchors the balance gates assert, with equal seeds producing equal
// RNG streams (stream equality holds up to float rounding; equation
// outputs agree statistically and exactly on analytic anchors).
internal static class SimDamageParity
{
    internal static int Run()
    {
        ExplosionEquationChecks.Run();
        int failures = 0;
        failures += Stream();
        failures += Anchors();
        failures += Transmission();
        failures += Frag();
        failures += GroundAnchors();
        failures += RolledMeans();
        failures += Twin();
        Console.WriteLine(failures == 0 ? "SIMDAMAGE OK" : "SIMDAMAGE FAILURES: " + failures);
        return failures;
    }

    private static long Um(float m)
    {
        return (long)Math.Round((double)m * 1000000.0);
    }

    private static int Mhp(float hp)
    {
        return (int)Math.Round((double)hp * 1000.0);
    }

    private static long Q(float v)
    {
        return (long)Math.Round((double)v * 1073741824.0);
    }

    private static SimBurstProfile SimProfile(GroundBurstProfile p)
    {
        switch (p)
        {
            case GroundBurstProfile.FragmentDominant: return SimBurstProfile.FragmentDominant;
            case GroundBurstProfile.Mixed: return SimBurstProfile.Mixed;
            default: return SimBurstProfile.PressureOnly;
        }
    }

    private static int Stream()
    {
        var f = new XorShift(7u);
        var s = new SimXorShift(7u);
        for (int i = 0; i < 3; i++)
        {
            long fq = (long)(f.NextUnit() * 1073741824f);
            long sq = s.NextQ30();
            long d = fq > sq ? fq - sq : sq - fq;
            if (d > 256)
                return Fail("xor stream diverges at draw " + i);
        }
        return 0;
    }

    private static int Anchors()
    {
        // Analytic anchor: at the casualty radius the expectation equals
        // the casualty pressure exactly on both sides.
        float fe = ExplosiveDamage.ExpectedDamage(14f, 58f, 5f, 400f, 0f, false, 58f);
        long ie = SimDamage.ExpectedDamageMhp(Um(14f), Um(58f), Mhp(5f), Mhp(400f),
            Um(0f), false, Um(58f));
        Console.WriteLine("  [info] casualty anchor: float=" + fe.ToString("F3")
            + " int=" + (ie / 1000.0).ToString("F3"));
        if (fe != 5f || ie != 5000L)
            return Fail("casualty anchor not exact");
        // Zero range caps at max on both sides (integer series
        // truncation stops just under the cap: 399.983 vs 400.000).
        float fz = ExplosiveDamage.ExpectedDamage(14f, 58f, 5f, 400f, 0f, false, 0f);
        long iz = SimDamage.ExpectedDamageMhp(Um(14f), Um(58f), Mhp(5f), Mhp(400f),
            Um(0f), false, Um(0f));
        if (Math.Abs(fz - 400f) > 0.001f || Math.Abs(iz / 1000.0 - 400.0) > 0.5)
            return Fail("zero-range cap diverges: float=" + fz.ToString("F3")
                + " int=" + (iz / 1000.0).ToString("F3"));
        // Pure pressure beyond the casualty radius is zero on both sides.
        float fp = ExplosiveDamage.ExpectedDamage(6f, 24f, 5f, 4280f, 0f, true, 30f);
        long ip = SimDamage.ExpectedDamageMhp(Um(6f), Um(24f), Mhp(5f), Mhp(4280f),
            Um(0f), true, Um(30f));
        if (fp != 0f || ip != 0L)
            return Fail("pure-pressure tail not zero");
        return 0;
    }

    private static int Transmission()
    {
        foreach (float obs in new float[] { 0f, 1f, 2f, 3f })
        {
            float f = ExplosiveDamage.BlastTransmission(obs);
            double i = SimDamage.BlastTransmissionQ30(Um(obs)) / 1073741824.0;
            if (Math.Abs(f - i) > 1e-6)
                return Fail("transmission diverges at " + obs.ToString("F1") + " m");
        }
        return 0;
    }

    private static int Frag()
    {
        float f = ExplosiveDamage.FragHitChance(65f, 65f);
        double i = SimDamage.FragHitChanceQ30(Um(65f), Um(65f)) / 1073741824.0;
        Console.WriteLine("  [info] frag chance at casualty: float=" + f.ToString("F4")
            + " int=" + i.ToString("F4"));
        if (Math.Abs(f - 0.3f) >= 0.06f)
            return Fail("float frag anchor moved: " + f.ToString("F4"));
        if (Math.Abs(f - i) > 0.002)
            return Fail("frag chance diverges: " + i.ToString("F4"));
        return 0;
    }

    private struct BurstRow
    {
        public GroundBurstProfile profile;
        public float lethal, casualty, peak;
    }

    private static int GroundAnchors()
    {
        var rows = new BurstRow[]
        {
            new BurstRow { profile = GroundBurstProfile.FragmentDominant, lethal = 5f, casualty = 15f, peak = 1f },
            new BurstRow { profile = GroundBurstProfile.FragmentDominant, lethal = 5f, casualty = 20f, peak = 1f },
            new BurstRow { profile = GroundBurstProfile.Mixed, lethal = 7f, casualty = 34f, peak = 40f },
            new BurstRow { profile = GroundBurstProfile.Mixed, lethal = 14f, casualty = 58f, peak = 400f },
            new BurstRow { profile = GroundBurstProfile.Mixed, lethal = 10f, casualty = 34f, peak = 1060f },
            new BurstRow { profile = GroundBurstProfile.PressureOnly, lethal = 6f, casualty = 24f, peak = 4280f },
        };
        foreach (var row in rows)
        {
            float anchor = ExplosiveDamage.GroundCasualtyPressure(row.profile);
            var frng = new XorShift(1234u);
            var srng = new SimXorShift(1234u);
            int flethalOK = 0, slethelOK = 0, fcas = 0, scas = 0;
            const int trials = 10000;
            for (int i = 0; i < trials; i++)
            {
                float fl = ExplosiveDamage.ResolveGroundBurst(row.profile, row.lethal,
                    row.casualty, anchor, row.peak, 0f, 0f, row.lethal, 1f, 1f, 0, 0, false, ref frng);
                float fc = ExplosiveDamage.ResolveGroundBurst(row.profile, row.lethal,
                    row.casualty, anchor, row.peak, 0f, 0f, row.casualty, 1f, 1f, 0, 0, false, ref frng);
                long sl = SimDamage.ResolveGroundBurstMhp(SimProfile(row.profile), Um(row.lethal),
                    Um(row.casualty), Mhp(anchor), Mhp(row.peak), 0L, 0L, Um(row.lethal),
                    1073741824L, 1073741824L, 0, 0, false, ref srng);
                long sc = SimDamage.ResolveGroundBurstMhp(SimProfile(row.profile), Um(row.lethal),
                    Um(row.casualty), Mhp(anchor), Mhp(row.peak), 0L, 0L, Um(row.casualty),
                    1073741824L, 1073741824L, 0, 0, false, ref srng);
                if (fl >= 10f) flethalOK++;
                if (sl >= 10000L) slethelOK++;
                if (fc >= 5f) fcas++;
                if (sc >= 5000L) scas++;
            }
            double fp = (double)fcas / trials, sp = (double)scas / trials;
            Console.WriteLine("  [info] " + row.profile + " " + row.lethal.ToString("F0")
                + "/" + row.casualty.ToString("F0") + ": lethal>=10 float=" + flethalOK
                + " int=" + slethelOK + " casualty~half float=" + fp.ToString("F3")
                + " int=" + sp.ToString("F3"));
            if (flethalOK != trials || slethelOK != trials)
                return Fail("lethal guarantee broken");
            if (Math.Abs(fp - 0.5) > 0.02 || Math.Abs(sp - 0.5) > 0.02)
                return Fail("casualty median broken");
            if (Math.Abs(fp - sp) > 0.015)
                return Fail("casualty median diverges between sides");
        }
        return 0;
    }

    private static int RolledMeans()
    {
        // 155mm Mixed at 40 m, open: same seeds both sides, means agree.
        double fsum = 0, ssum = 0;
        const int trials = 2000;
        var frng = new XorShift(XorShift.MixSeed(11u));
        var srng = new SimXorShift(SimXorShift.MixSeed(11u));
        for (int i = 0; i < trials; i++)
        {
            fsum += ExplosiveDamage.ResolveGroundBurst(GroundBurstProfile.Mixed, 14f, 58f,
                ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed), 400f,
                0f, 0f, 40f, 1f, 1f, 0, 0, false, ref frng);
            ssum += SimDamage.ResolveGroundBurstMhp(SimBurstProfile.Mixed, Um(14f), Um(58f),
                Mhp(ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed)),
                Mhp(400f), 0L, 0L, Um(40f), 1073741824L, 1073741824L, 0, 0, false, ref srng);
        }
        double fm = fsum / trials, sm = ssum / trials / 1000.0;
        Console.WriteLine("  [info] 155mm @40 m rolled mean: float=" + fm.ToString("F2")
            + " int=" + sm.ToString("F2"));
        if (Math.Abs(fm - sm) / fm > 0.02)
            return Fail("rolled mean diverges");
        // Front-armor run exercises the third roll on both sides.
        fsum = 0;
        ssum = 0;
        frng = new XorShift(XorShift.MixSeed(13u));
        srng = new SimXorShift(SimXorShift.MixSeed(13u));
        for (int i = 0; i < trials; i++)
        {
            fsum += ExplosiveDamage.ResolveExposedDamage(16f, 65f, 5f, 400f, 0f, false,
                0f, 20f, 1f, 1f, 0, true, ref frng);
            ssum += SimDamage.ResolveExposedDamageMhp(Um(16f), Um(65f), Mhp(5f), Mhp(400f),
                0L, false, 0L, Um(20f), 1073741824L, 1073741824L, 0, true, ref srng);
        }
        fm = fsum / trials;
        sm = ssum / trials / 1000.0;
        Console.WriteLine("  [info] front-armor rolled mean: float=" + fm.ToString("F2")
            + " int=" + sm.ToString("F2"));
        if (Math.Abs(fm - sm) / fm > 0.02)
            return Fail("front-armor mean diverges");
        return 0;
    }

    private static int Twin()
    {
        var a = new SimXorShift(SimXorShift.MixSeed(7u));
        var b = new SimXorShift(SimXorShift.MixSeed(7u));
        for (int i = 0; i < 100; i++)
        {
            long da = SimDamage.ResolveGroundBurstMhp(SimBurstProfile.Mixed, Um(14f), Um(58f),
                Mhp(ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed)),
                Mhp(400f), 0L, 0L, Um(40f), 1073741824L, 1073741824L, 0, 0, false, ref a);
            long db = SimDamage.ResolveGroundBurstMhp(SimBurstProfile.Mixed, Um(14f), Um(58f),
                Mhp(ExplosiveDamage.GroundCasualtyPressure(GroundBurstProfile.Mixed)),
                Mhp(400f), 0L, 0L, Um(40f), 1073741824L, 1073741824L, 0, 0, false, ref b);
            if (da != db)
                return Fail("integer damage is not repeatable");
        }
        return 0;
    }

    private static int Fail(string message)
    {
        Console.WriteLine("  [FAIL] " + message);
        return 1;
    }
}
