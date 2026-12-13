using System;
using OCP;
using Sim.Core;

// ADR-001 Q1 direct-fire decision core: the integer FinishShot, frontal
// arc, elevation, flank memory, and turret traverse must reproduce the
// float DirectFire/AimTurret behavior within tight bounds on scripted
// fixtures, with equal seeds producing equal streams. Ray traversal
// (grid, body scan, occlusion) stays Runtime.
internal static class SimDirectFireParity
{
    internal static int Run()
    {
        int failures = 0;
        failures += Elevation();
        failures += Frontal();
        failures += FinishShots();
        failures += DamageFormula();
        failures += Boundary();
        failures += Flanking();
        failures += Traverse();
        failures += Twin();
        Console.WriteLine(failures == 0 ? "SIMDIRECT OK" : "SIMDIRECT FAILURES: " + failures);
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

    private static int Udeg(float rad)
    {
        return (int)Math.Round((double)rad * 57295779.51308232);
    }

    private static int Elevation()
    {
        float[] heights = { -3f, 0f, 2f, 3f, 5f };
        foreach (float s in heights)
        {
            foreach (float t in heights)
            {
                foreach (var flags in new[] { new[] { false, false }, new[] { true, false }, new[] { false, true } })
                {
                    float f = DirectFire.ElevationMultiplier(s, t, flags[0], flags[1]);
                    int e = SimDirectFire.SimElevationPerMille(Um(s), Um(t), flags[0], flags[1]);
                    if ((int)Math.Round(f * 1000f) != e)
                        return Fail("elevation mismatch at " + s + "/" + t);
                }
            }
        }
        return 0;
    }

    private static int Frontal()
    {
        // Exact-boundary bearings (60/300 deg) may flip on float rounding;
        // they are reported, not asserted. Everything else must agree.
        int bad = 0;
        int tested = 0;
        for (int deg = 0; deg < 360; deg += 5)
        {
            if (deg == 60 || deg == 300)
                continue;
            double r = deg * Math.PI / 180.0;
            float sx = (float)(10.0 * Math.Sin(r));
            float sz = (float)(10.0 * Math.Cos(r));
            bool f = DirectFire.IsFrontal(sx, sz, 0f, 1f);
            bool s = SimDirectFire.SimIsFrontal(Um(sx), Um(sz), 0L, 1073741824L);
            tested++;
            if (f != s)
            {
                bad++;
                Console.WriteLine("  [info] frontal flip at " + deg + " deg");
            }
        }
        foreach (float deg in new float[] { 59.9f, 60f, 60.1f, 299.9f, 300f, 300.1f })
        {
            double r = deg * Math.PI / 180.0;
            float sx = (float)(10.0 * Math.Sin(r));
            float sz = (float)(10.0 * Math.Cos(r));
            bool f = DirectFire.IsFrontal(sx, sz, 0f, 1f);
            bool s = SimDirectFire.SimIsFrontal(Um(sx), Um(sz), 0L, 1073741824L);
            Console.WriteLine("  [info] frontal boundary " + deg.ToString("F1")
                + " deg: float=" + f + " int=" + s);
        }
        Console.WriteLine("  [info] frontal grid: " + bad + "/" + tested + " off-boundary flips");
        if (bad > 0)
            return Fail("frontal arc diverges off-boundary");
        return 0;
    }

    private struct FinishCase
    {
        public string tag;
        public int baseDamage;
        public float[] heights;
        public bool[] crested;
        public float muzzleX, muzzleZ;
        public int directArmor;
        public float minRed, maxRed;
    }

    private static int FinishShots()
    {
        var cases = new FinishCase[]
        {
            new FinishCase { tag = "no armor", baseDamage = 10000, muzzleX = 0f, muzzleZ = 60f },
            new FinishCase { tag = "flat armor 3", baseDamage = 10000, muzzleX = 0f, muzzleZ = 60f, directArmor = 3000 },
            new FinishCase { tag = "frontal", baseDamage = 10000, muzzleX = 0f, muzzleZ = 60f,
                directArmor = 2000, minRed = 0.5f, maxRed = 0.9f },
            new FinishCase { tag = "rear", baseDamage = 10000, muzzleX = 0f, muzzleZ = 40f,
                directArmor = 2000, minRed = 0.5f, maxRed = 0.9f },
            new FinishCase { tag = "high ground", baseDamage = 10000, muzzleX = 0f, muzzleZ = 60f,
                heights = new float[] { 0f, 3f } },
            new FinishCase { tag = "low ground crested", baseDamage = 10000, muzzleX = 0f, muzzleZ = 60f,
                heights = new float[] { 3f, 0f }, crested = new bool[] { false, true } },
        };
        foreach (var c in cases)
        {
            var bodies = new CombatBody[2];
            bodies[0] = new CombatBody { x = 0f, z = 50f, halfWidth = 0.5f, halfLength = 0.5f, topY = 2f };
            bodies[1] = new CombatBody { x = 0f, z = 0f, halfWidth = 0.5f, halfLength = 0.5f, topY = 2f };
            BodyArmor[] armor = null;
            if (c.directArmor != 0 || c.minRed != 0f || c.maxRed != 0f)
            {
                armor = new BodyArmor[2];
                armor[0] = new BodyArmor { fx = 0f, fz = 1f, minReduction = c.minRed,
                    maxReduction = c.maxRed, directArmor = c.directArmor };
            }
            var shot = new DirectShot { ox = c.muzzleX, oy = 1.5f, oz = c.muzzleZ,
                dx = 0f, dy = 0f, dz = -1f, maxDistance = 1000f, baseDamage = c.baseDamage,
                excludeIndex = 1 };
            const int trials = 2000;
            var frng = new XorShift(1234u);
            var srng = new SimXorShift(1234u);
            double fsum = 0, ssum = 0;
            double worst = 0;
            int zeroMismatch = 0;
            var fmem = new FlankMemory();
            var smem = new SimDirectFire.SimFlankMemory();
            for (int i = 0; i < trials; i++)
            {
                float froll = frng.NextUnit();
                long sroll = srng.NextQ30();
                var fh = DirectFire.FinishShot(shot, froll, bodies, armor, null, 0f,
                    c.heights, c.crested, 0, 50f, 1000f, ref frng);
                int flank = smem.RecordAndBonus(i * 100, 0);
                var sh = SimDirectFire.FinishShotMhp(0, Um(50f), c.baseDamage, sroll,
                    0, c.heights == null ? 1000 :
                    SimDirectFire.SimElevationPerMille(Um(c.heights[1]), Um(c.heights[0]),
                        c.crested != null && c.crested[1], c.crested != null && c.crested[0]),
                    c.directArmor, Q(c.minRed), Q(c.maxRed),
                    Um(shot.ox - bodies[0].x), Um(shot.oz - bodies[0].z), 0L, 1073741824L,
                    flank, ref srng);
                fsum += fh.damage;
                ssum += sh.DamageMhp;
                double gap = Math.Abs(fh.damage - sh.DamageMhp);
                if (gap > worst)
                    worst = gap;
                if ((fh.damage == 0) != (sh.DamageMhp == 0))
                    zeroMismatch++;
            }
            double fm = fsum / trials, sm = ssum / trials;
            Console.WriteLine("  [info] finish " + c.tag + ": mean float=" + (fm / 1000.0).ToString("F3")
                + " int=" + (sm / 1000.0).ToString("F3") + " worst=" + (worst / 1000.0).ToString("F3")
                + " zero mismatch=" + zeroMismatch);
            if (Math.Abs(fm - sm) / fm > 0.005)
                return Fail(c.tag + " mean diverges");
            if (worst > 50.0)
                return Fail(c.tag + " per-shot gap " + (worst / 1000.0).ToString("F3"));
            if (zeroMismatch > 0)
                return Fail(c.tag + " zero-damage mismatches " + zeroMismatch);
        }
        return 0;
    }

    private static int DamageFormula()
    {
        // Fixed 0.5, 1.0 and maximum representable rolls. Apply both flat
        // deductions before +25% elevation, +50% flank and 50% frontal armor.
        var rng = new SimXorShift(1234u);
        long one = SimFixed.OneQ30;
        long[] rolls = { 0, one / 2, one - 1 };
        int[] expected = { 0, 7500, 16875 };
        for (int i = 0; i < rolls.Length; i++)
        {
            var hit = SimDirectFire.FinishShotMhp(0, Um(50), 20000, rolls[i], 9000,
                1250, 3000, one / 2, one / 2, 0, Um(10), 0, one, 1500, ref rng);
            if (hit.DamageMhp != expected[i])
                return Fail("stacked damage formula at roll " + i + ": " + hit.DamageMhp);
        }
        var glancing = SimDirectFire.FinishShotMhp(0, Um(50), 19000, 0, 9000,
            1000, 0, 0, 0, 0, 0, 0, 0, 1000, ref rng);
        if (glancing.DamageMhp != 500)
            return Fail("sub-HP damage changed: " + glancing.DamageMhp);
        var massive = SimDirectFire.FinishShotMhp(0, Um(50), int.MaxValue, one - 1, 0,
            1250, 0, 0, 0, 0, 0, 0, 0, 1500, ref rng);
        if (massive.DamageMhp != int.MaxValue)
            return Fail("damage exceeding Int32 should saturate: " + massive.DamageMhp);
        Console.WriteLine("  [pass] stacked damage: 0 / 7500 / 16875 mhp; glancing hit: 500 mhp");
        return 0;
    }

    private static int Boundary()
    {
        // Near-boundary armor: base 10, flat armor 12 hovers around the
        // zero-damage boundary; agreement must stay high.
        var bodies = new CombatBody[2];
        bodies[0] = new CombatBody { x = 0f, z = 50f, halfWidth = 0.5f, halfLength = 0.5f, topY = 2f };
        bodies[1] = new CombatBody { x = 0f, z = 0f, halfWidth = 0.5f, halfLength = 0.5f, topY = 2f };
        var armor = new BodyArmor[2];
        armor[0] = new BodyArmor { fx = 0f, fz = 1f, directArmor = 12000 };
        var shot = new DirectShot { ox = 0f, oy = 1.5f, oz = 60f, dx = 0f, dy = 0f, dz = -1f,
            maxDistance = 1000f, baseDamage = 10000, excludeIndex = 1 };
        const int trials = 5000;
        var frng = new XorShift(99u);
        var srng = new SimXorShift(99u);
        int zeroMismatch = 0;
        for (int i = 0; i < trials; i++)
        {
            float froll = frng.NextUnit();
            long sroll = srng.NextQ30();
            var fh = DirectFire.FinishShot(shot, froll, bodies, armor, null, 0f,
                null, null, 0, 50f, 1000f, ref frng);
            var sh = SimDirectFire.FinishShotMhp(0, Um(50f), 10000, sroll,
                0, 1000, 12000, 0L, 0L, Um(0f), Um(10f), 0L, 1073741824L,
                1000, ref srng);
            if ((fh.damage == 0) != (sh.DamageMhp == 0))
                zeroMismatch++;
        }
        Console.WriteLine("  [info] boundary: zero mismatch=" + zeroMismatch);
        if (zeroMismatch > 25)
            return Fail("boundary agreement too low");
        return 0;
    }

    private static int Flanking()
    {
        var fmem = new FlankMemory();
        var smem = new SimDirectFire.SimFlankMemory();
        int[] timesMs = { 0, 1000, 2000, 11000, 11000 };
        float[] bearingsDeg = { 0f, 90f, 92f, 90f, 0f };
        for (int i = 0; i < timesMs.Length; i++)
        {
            float fb = bearingsDeg[i] * (float)Math.PI / 180f;
            float fm = fmem.RecordAndBonus(timesMs[i] / 1000f, fb);
            int sm = smem.RecordAndBonus(timesMs[i], Udeg(fb));
            Console.WriteLine("  [info] flank step " + i + ": float=" + fm.ToString("F1")
                + " int=" + (sm / 1000.0).ToString("F1"));
            if (Math.Abs(fm * 1000f - sm) > 1f)
                return Fail("flank multiplier diverges at step " + i);
        }
        return 0;
    }

    private static float FloatWrapPi(float a)
    {
        while (a > MathF.PI)
            a -= MathF.PI * 2f;
        while (a <= -MathF.PI)
            a += MathF.PI * 2f;
        return a;
    }

    private static bool FloatAimTurret(float hullYaw, float mountDir, float half, float travRate,
        ref float turretYaw, float dx, float dz, float dt, bool limitElev,
        float minElev, float maxElev, float elevRate, float targetY, float muzzleY,
        ref float pitch, float eps, out float aimErrOut, out float pitchErrOut)
    {
        float desired = MathF.Atan2(dx, dz);
        float center = hullYaw + mountDir;
        if (travRate <= 0f || half <= 0f)
        {
            turretYaw = center;
        }
        else
        {
            float rel = FloatWrapPi(desired - center);
            float clamped = rel;
            if (clamped > half)
                clamped = half;
            else if (clamped < -half)
                clamped = -half;
            float t = turretYaw;
            float d = FloatWrapPi(center + clamped - t);
            float step = travRate * dt;
            if (d > step)
                t += step;
            else if (d < -step)
                t -= step;
            else
                t = center + clamped;
            turretYaw = t;
        }
        bool pitchReady = true;
        pitchErrOut = 0f;
        if (limitElev)
        {
            float distXZ = MathF.Sqrt(dx * dx + dz * dz);
            float p = MathF.Atan2(targetY - muzzleY, distXZ);
            float goal = Math.Min(maxElev, Math.Max(minElev, p));
            float pitchStep = Math.Max(0f, elevRate) * dt;
            float delta = goal - pitch;
            pitch += Math.Min(pitchStep, Math.Max(-pitchStep, delta));
            pitchErrOut = Math.Abs(p - pitch);
            pitchReady = p >= minElev && p <= maxElev && pitchErrOut <= eps;
        }
        float aimErr = FloatWrapPi(desired - turretYaw);
        if (aimErr < 0f)
            aimErr = -aimErr;
        aimErrOut = aimErr;
        return pitchReady && aimErr <= eps;
    }

    private static int Traverse()
    {
        // Scenario: limited arc, rate slew, then pitch clamp; compare a
        // float transliteration against the integer port every tick.
        float hull = 0f, mount = 0f, half = 0.5f, rate = 1f;
        float turret = 2f, pitch = 0f;
        long hullU = 0L, mountU = 0L, halfU = Udeg(0.5f), rateU = Udeg(1f);
        long turretU = Udeg(2f), pitchU = 0L;
        float dx = 10f, dz = 0f;
        long dxU = Um(10f), dzU = Um(0f);
        double worstYaw = 0, worstPitch = 0;
        int alignFlip = 0;
        double flipGapUdeg = 99.0 * 57295779.51308232;
        for (int tick = 0; tick < 40; tick++)
        {
            float ferr, perr;
            bool fa = FloatAimTurret(hull, mount, half, rate, ref turret, dx, dz, 0.1f,
                true, Udeg(-0.2f) / 57295779.51308232f, 0.5f, 1f, 5f, 1f, ref pitch, 0.035f,
                out ferr, out perr);
            bool sa = SimDirectFire.AimTurretUdeg(hullU, mountU, halfU, rateU, ref turretU,
                dxU, dzU, 100L, true, Udeg(-0.2f), Udeg(0.5f), Udeg(1f), Um(5f), Um(1f),
                ref pitchU, Udeg(0.035f));
            double dy = Math.Abs(turret - turretU / 57295779.51308232);
            double dp = Math.Abs(pitch - pitchU / 57295779.51308232);
            if (dy > worstYaw)
                worstYaw = dy;
            if (dp > worstPitch)
                worstPitch = dp;
            if (fa != sa)
            {
                alignFlip++;
                // Flip source is the nearer of the yaw / pitch gates
                // (aligned = pitchReady && aimErr <= eps).
                double gap = Math.Min(Math.Abs(ferr - 0.035f), Math.Abs(perr - 0.035f))
                    * 57295779.51308232;
                if (gap < flipGapUdeg)
                    flipGapUdeg = gap;
            }
        }
        Console.WriteLine("  [info] traverse worst yaw=" + (worstYaw * 57295779.51308232).ToString("F1")
            + " udeg pitch=" + (worstPitch * 57295779.51308232).ToString("F1") + " udeg flips="
            + alignFlip + " nearest-gate=" + flipGapUdeg.ToString("F1") + " udeg");
        // Track budget 100 udeg: float32 accumulation over 40 slews, four
        // orders below the 2M-udeg align gate.
        if (worstYaw * 57295779.51308232 > 100.0 || worstPitch * 57295779.51308232 > 100.0)
            return Fail("traverse diverges");
        // Aligned flags may only disagree within 2 udeg of a gate:
        // that is float/int boundary rounding, not logic drift.
        if (alignFlip > 0 && flipGapUdeg > 2.0)
            return Fail("aligned flag flips off-gate");
        return 0;
    }

    private static int Twin()
    {
        var a = new SimXorShift(7u);
        var b = new SimXorShift(7u);
        for (int i = 0; i < 100; i++)
        {
            var ha = SimDirectFire.FinishShotMhp(0, Um(50f), 10000, a.NextQ30(),
                0, 1000, 2000, Q(0.5f), Q(0.9f), Um(0f), Um(10f), 0L, 1073741824L,
                1500, ref a);
            var hb = SimDirectFire.FinishShotMhp(0, Um(50f), 10000, b.NextQ30(),
                0, 1000, 2000, Q(0.5f), Q(0.9f), Um(0f), Um(10f), 0L, 1073741824L,
                1500, ref b);
            if (ha.DamageMhp != hb.DamageMhp)
                return Fail("integer finish is not repeatable");
        }
        long ty1 = Udeg(2f), p1 = 0L, ty2 = Udeg(2f), p2 = 0L;
        for (int i = 0; i < 40; i++)
        {
            bool a1 = SimDirectFire.AimTurretUdeg(0L, 0L, Udeg(0.5f), Udeg(1f), ref ty1,
                Um(10f), Um(0f), 100L, false, 0L, 0L, 0L, 0L, 0L, ref p1, 35000L);
            bool a2 = SimDirectFire.AimTurretUdeg(0L, 0L, Udeg(0.5f), Udeg(1f), ref ty2,
                Um(10f), Um(0f), 100L, false, 0L, 0L, 0L, 0L, 0L, ref p2, 35000L);
            if (ty1 != ty2 || p1 != p2 || a1 != a2)
                return Fail("integer traverse is not repeatable");
        }
        return 0;
    }

    private static int Fail(string message)
    {
        Console.WriteLine("  [FAIL] " + message);
        return 1;
    }
}
