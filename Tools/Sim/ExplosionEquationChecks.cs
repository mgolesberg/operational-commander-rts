using System;
using Sim.Core;

internal static class ExplosionEquationChecks
{
    const long One = SimFixed.OneQ30;
    static readonly int[] Open = new int[9];

    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Explosion equations: " + name);
    }

    static void Near(long q30, double expected, string name) =>
        Check(Math.Abs((double)q30 / One - expected) < 1e-6, name);

    internal static void Run()
    {
        ExplosionGameplayChecks.Run();
        var f = new ExplosionEquations(100, 200, 0, 20000);
        Check(f.Warnings == ExplosionWarnings.None && f.LastBlastCm == -1, "valid fragmentation");
        Check(f.LethalOutcomeQ30 < .96 * One && f.LethalOutcomeQ30 > .95 * One, "strict lethal boundary");
        Near(f.CasualtyOutcomeQ30, .5, "strict casualty boundary");
        Near(f.CasualtyChanceQ30, .5 / (.25 + .75 * (1.5 - 4001.0/5000)), "exclude exactly 4 HP");
        for (int hp = 20; hp <= 44; hp++)
        {
            var profile = new ExplosionEquations(100, 200, 0, hp * 1000);
            Near(profile.CasualtyOutcomeQ30, .5, "strict >4 anchor");
            Near(profile.OverNineAtCasualtyQ30, .25 * profile.CasualtyChanceQ30 / One, "only full hits exceed 9");
            Check(profile.LethalOutcomeQ30 > .95 * One && profile.OverNineAtCasualtyQ30 < One/4, "tail bounds");
        }
        Near(f.WeakeningQ30(100), 0, "full strength at lethal radius");
        Near(f.WeakeningQ30(200), .75, "casualty weakening");
        Near(f.WeakeningQ30(800), .9375, "outer weakening");
        int[] blocked = { 1, 1, 1, 1, 1, 1, 1, 1, 1 };
        Check(f.ResolveMhp(0, 5000, blocked, 0, false, false, 0, 0, 1234) == 0, "complete fragment cover");
        Near(f.UnobstructedQ30(100, 5000), .96, "lethal anchor");
        Near(f.UnobstructedQ30(100, 10000), 1 - .04 * .04, "double area");
        Near(f.UnobstructedQ30(100, 2500), .8, "half area");
        Check(f.UnobstructedQ30(1000, 1000000) == 0, "cutoff for large box");
        Check(f.UnobstructedQ30(0, 0) == 0, "empty silhouette");
        Check(ExplosionEquations.ClosestDistanceCm(0, 0, 0, 201, 200, 300) == 0, "inside");
        Check(ExplosionEquations.ClosestDistanceCm(1030, 100, 190, 2000, 200, 300) == 50, "building corner");
        Check(ExplosionEquations.ProjectedAreaCm2(200, 200, 300, 0, One, 0) == 60000, "front");
        Check(ExplosionEquations.ProjectedAreaCm2(200, 200, 300, 0, 0, One) == 40000, "top");
        Check(ExplosionEquations.ProjectedAreaCm2(200, 200, 300, One*3/5, One*4/5, 0) == 84000, "oblique");
        for (int d = 1; d <= f.SearchCm; d++)
        {
            long p = f.UnobstructedQ30(d, 5000);
            Check(p <= f.UnobstructedQ30(d-1, 5000), "distance monotonicity");
            Check(p <= f.UnobstructedQ30(d, 10000), "area monotonicity");
        }
        var weak = new ExplosionEquations(100, 200, 0, 1000);
        Check(weak.Warnings == (ExplosionWarnings.BelowLethalMinimum | ExplosionWarnings.LethalImpossible |
            ExplosionWarnings.CasualtyImpossible | ExplosionWarnings.CasualtyClamped), "impossible thresholds");
        Check(new ExplosionEquations(100, 200, 0, 19999).Warnings == ExplosionWarnings.BelowLethalMinimum,
            "design warning distinct from impossibility");

        var standard = new ExplosionEquations(0, 200, 9000, 0);
        Near(standard.BlastFalloffQ30(500), .25, "five metre default");
        Check(standard.LastBlastCm == 1000 && standard.BlastFalloffQ30(1000) > 0 &&
            standard.BlastFalloffQ30(1001) == 0, "five metre cutoff");

        var b = new ExplosionEquations(0, 200, 121000, 0, scaleCm: 100);
        Check(b.LastBlastCm == 1000 && b.BlastSearchCm == 1000, "blast equals search limit");
        bool rejected = false;
        try { _ = new ExplosionEquations(0, 200, 121001, 0, scaleCm: 100); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "fractional excess must fail");
        var fractional = new ExplosionEquations(0, 200, 4001, 0, scaleCm: 100);
        Check(fractional.LastBlastCm == 100 && fractional.BlastSearchCm == 101, "rounded search bound");
        Check(!fractional.NeedsExposure(101, 5000, 1234), "no extension by favorable roll");
        Check(fractional.ResolveMhp(101, 5000, Open, 0, false, false, 0, 0, 1234) == 0, "exclude rounded excess");
        Check(b.ResolveMhp(1000, 5000, Open, 0, false, false, 0, 0, 1234) > 0, "include exact blast boundary");
        Check(new ExplosionEquations(0, 200, 1000, 0).LastBlastCm == 0, "origin only");
        Check(new ExplosionEquations(0, 200, 999, 0).LastBlastCm == -1, "subthreshold");
        Near(b.BlastFalloffQ30(100), .25, "inverse square");
        Near(b.TransmissionQ30(0), 1, "clear");
        Near(b.TransmissionQ30(50), .5, "half thickness");
        Near(b.TransmissionQ30(250), 1.0 / 32, "no old depth cap");
        Check(b.ResolveMhp(0, 5000, blocked, 511, true, true, 0, 0, 1234) ==
            b.ResolveMhp(0, 5000, blocked, 0, false, false, 0, 0, 1234), "no clear front sample");
        var massive = new ExplosionEquations(100, 150000, int.MaxValue, int.MaxValue);
        Check(massive.ResolveMhp(0, 5000, Open, 0, false, true, 0, 0, 1234) == int.MaxValue, "saturation");

        var combined = new ExplosionEquations(100, 200, 121000, 20000, scaleCm: 100);
        int[] cover = { 0, 0, 0, 0, 0, 0, 50, 100, 150 };
        int hits = 0, lethal = 0, casualty = 0, tail = 0, skipped = 0;
        var seeds = new SimXorShift(1234);
        const int n = 100000;
        for (int i = 0; i < n; i++)
        {
            uint seed = (uint)seeds.NextQ30();
            int Damage(int distance) => f.ResolveMhp(distance, 5000, Open, 0, false, false, 0, 0, seed);
            if (Damage(100) > 10000) lethal++;
            if (Damage(200) > 4000) casualty++;
            if (Damage(800) > 0) tail++;
            if (!f.NeedsExposure(800, 5000, seed))
            {
                skipped++;
                Check(Damage(800) == 0, "early-out parity");
            }
            if (i >= 10000) continue;

            double Draw(uint purpose) => new SimXorShift(SimXorShift.MixSeed(seed ^ purpose)).NextQ30() / (double)One;
            bool hit = Draw(1) < .96 * 6 / 9;
            if (hit) hits++;
            double frag = hit ? Math.Max(0, 20000 * (.5 + Draw(3)) - 5000) * 1.25 : 0;
            double blast = Math.Max(0, 121000 * .25 * (6 + .5 + .25 + .125) / 9 * (.5 + Draw(4)) - 2500);
            double armor = .5 - .4 * Draw(5);
            int Resolve(ExplosionEquations eq, int mask) => eq.ResolveMhp(100, 5000, cover, mask, true, true, 5000, 2500, seed);
            Check(Math.Abs(Resolve(combined, 63) - (int)((frag + blast) * armor)) <= 1, "one frontal roll");
            Check(Math.Abs(Resolve(combined, 31) - (int)(frag + blast)) <= 1, "non-front sample");
            Check(Math.Abs(Resolve(b, 63) - (int)(blast * armor)) <= 1, "protected blast alone");
            Check(Math.Abs(Resolve(f, 63) - (int)(frag * armor)) <= 1, "protected fragments alone");
            Check(combined.ResolveMhp(100, 5000, cover, 63, false, false, int.MaxValue, int.MaxValue, seed) == 0,
                "no chip damage");
        }
        Console.WriteLine($"Explosion equations seed 1234, n={n}: lethal {lethal}, casualty {casualty}, tail {tail}, skipped {skipped}");
        Check(lethal > 95000 && Math.Abs(casualty - 50000) <= 500 && tail < 10000, "reference outcomes");
        Check(hits > 0 && hits < 10000 && skipped > 0, "exercise misses and hits");
    }
}
