using System;
using OCP;
using Sim.Core;

// ADR-001 Q1 fixed-point firing, foundation slice: the integer Step and
// TimeToImpact must reproduce the float Ballistics equation within tight
// bounds on representative trajectories, and be exactly repeatable.
// SolveLaunch (sin/cos) and the damage equation stay float until the
// solver port slice.
internal static class FixedBallistics
{
    internal static int Run()
    {
        int failures = 0;
        failures += Sqrt();
        failures += Case("mortar 300 m", 0f, 2f, 0f, 300f, 0f, 250f, 1e-4f);
        failures += Case("grenade 15 m", 0f, 1.5f, 0f, 15f, 0f, 15f, 1e-4f);
        failures += Direct("flat 150/120", 0f, 2f, 0f, 150f, 120f, 0f, 1e-4f);
        failures += PerStep();
        failures += Twin();
        failures += Solver("mortar 300 m", 0f, 2f, 0f, 300f, 0f, 250f, 1e-4f);
        failures += Solver("grenade 15 m", 0f, 1.5f, 0f, 15f, 0f, 15f, 1e-4f);
        failures += Solver("155 lane", 30f, 25f, 44.5f, 200.5f, 44.5f, 650f, 2e-5f);
        failures += Solver("227 lane", 30f, 25f, 300f, 200f, 300f, 900f, 2e-5f);
        failures += SolverTwin();
        failures += Indirect();
        Console.WriteLine(failures == 0 ? "FIXEDBALL OK" : "FIXEDBALL FAILURES: " + failures);
        return failures;
    }

    private static int Indirect()
    {
        const long maximum = 7_240_000;
        const long one = SimFixed.OneQ30;
        var origin = new IndirectPointMm(25_000, 200_000);
        var target = new IndirectPointMm(325_500, 242_500);
        var velocity = new IndirectPointMm(1_500, -500);
        var aim = SimIndirectTrajectory.Lead(origin, target, velocity, maximum, true);
        double x = target.X, y = target.Y;
        for (int i = 0; i < 4; i++)
        {
            double range = Math.Sqrt(Math.Pow(x - origin.X, 2) + Math.Pow(y - origin.Y, 2));
            double seconds = 1.5 * (1 + 5 * Math.Sqrt(range / maximum));
            x = target.X + velocity.X * seconds;
            y = target.Y + velocity.Y * seconds;
        }
        if (Math.Abs(aim.X - x) > 4 || Math.Abs(aim.Y - y) > 4)
            return Fail("indirect lead diverged by more than 4 mm");
        if (SimIndirectTrajectory.DurationMs(maximum, maximum, true) != 9000 ||
            SimIndirectTrajectory.CepMm(0, maximum, 1000, 18000, one * 3 / 2, 0) != 1000 ||
            SimIndirectTrajectory.CepMm(maximum, maximum, 1000, 18000, one * 3 / 2, 0) != 18000)
            return Fail("indirect flight time or CEP endpoint changed");

        long mortarTime = SimIndirectTrajectory.DurationMs(2_000_000, 5_600_000, true, 250_000);
        long howitzerTime = SimIndirectTrajectory.DurationMs(2_000_000, 22_000_000, false, 650_000);
        if (mortarTime != 12000 || howitzerTime != 3077 ||
            SimIndirectTrajectory.DurationMs(0, 5_600_000, true, 250_000) != 1500)
            return Fail("indirect authored speed or close-range delay");

        var reference = new XorShift(1234);
        var rng = new SimXorShift(1234);
        double dx = aim.X - origin.X, dy = aim.Y - origin.Y;
        double axisLength = Math.Sqrt(dx * dx + dy * dy);
        const int cep = 3000;
        double aspect = Math.Sqrt(2);
        for (int i = 0; i < 256; i++)
        {
            double angle = 2 * Math.PI * reference.NextUnit();
            double radius = cep * Math.Sqrt(Math.Log(Math.Max(1e-7, 1.0 - reference.NextUnit())) / Math.Log(0.5));
            double along = radius * Math.Cos(angle) * aspect;
            double cross = radius * Math.Sin(angle) / aspect;
            x = aim.X + (dx * along + dy * cross) / axisLength;
            y = aim.Y + (dy * along - dx * cross) / axisLength;
            var impact = SimIndirectTrajectory.Scatter(origin, aim, cep, 2 * one, ref rng);
            if (Math.Abs(impact.X - x) > 6 || Math.Abs(impact.Y - y) > 6)
                return Fail("seeded indirect scatter diverged by more than 6 mm");
        }
        Console.WriteLine("  [PASS] indirect lead, CEP, flight time, and 256 seeded scatter samples");
        return 0;
    }

    private static long Um(float m)
    {
        return (long)Math.Round((double)m * 1000000.0);
    }

    private static int Case(string tag, float ox, float oy, float oz,
        float tx, float tz, float speed, float drag)
    {
        float vx, vy, vz;
        Ballistics.SolveLaunch(ox, oy, oz, tx, tz, 0f, speed, drag, out vx, out vy, out vz);
        return Impact(tag, ox, oy, oz, vx, vy, vz, drag);
    }

    private static int Direct(string tag, float ox, float oy, float oz,
        float vx, float vy, float vz, float drag)
    {
        return Impact(tag, ox, oy, oz, vx, vy, vz, drag);
    }

    private static int Impact(string tag, float ox, float oy, float oz,
        float vx, float vy, float vz, float drag)
    {
        float fix, fiz;
        float ft = Ballistics.TimeToImpact(ox, oy, oz, vx, vy, vz, drag, 0f, out fix, out fiz);
        long dq = SimBallistics.DragQ(drag);
        long iix, iiz;
        long it = SimBallistics.TimeToImpact(Um(ox), Um(oy), Um(oz), Um(vx), Um(vy), Um(vz), dq, 0L,
            out iix, out iiz);
        double dx = fix - iix / 1000000.0;
        double dz = fiz - iiz / 1000000.0;
        double dist = Math.Sqrt(dx * dx + dz * dz);
        double dtms = Math.Abs(ft * 1000.0 - it);
        Console.WriteLine("  [info] " + tag + ": impact gap=" + dist.ToString("F3")
            + " m time gap=" + dtms.ToString("F1") + " ms");
        if (dist > 0.05)
            return Fail(tag + " impact diverges: " + dist.ToString("F3") + " m");
        if (dtms > 25.0)
            return Fail(tag + " flight time diverges: " + dtms.ToString("F1") + " ms");
        return 0;
    }

    private static int PerStep()
    {
        float vx, vy, vz;
        Ballistics.SolveLaunch(0f, 2f, 0f, 300f, 0f, 0f, 250f, 1e-4f, out vx, out vy, out vz);
        float px = 0f, py = 2f, pz = 0f;
        var cur = new ShellState();
        cur.X = Um(px);
        cur.Y = Um(py);
        cur.Z = Um(pz);
        cur.VX = Um(vx);
        cur.VY = Um(vy);
        cur.VZ = Um(vz);
        long dq = SimBallistics.DragQ(1e-4f);
        double worst = 0;
        for (int i = 0; i < 200; i++)
        {
            float nx, ny, nz, nvx, nvy, nvz;
            Ballistics.Step(px, py, pz, vx, vy, vz, 1e-4f, 0.02f,
                out nx, out ny, out nz, out nvx, out nvy, out nvz);
            cur = SimBallistics.Step(cur, dq);
            double dx = Math.Abs(nx - cur.X / 1000000.0);
            double dy = Math.Abs(ny - cur.Y / 1000000.0);
            double dz = Math.Abs(nz - cur.Z / 1000000.0);
            double w = Math.Max(dx, Math.Max(dy, dz));
            if (w > worst)
                worst = w;
            px = nx;
            py = ny;
            pz = nz;
            vx = nvx;
            vy = nvy;
            vz = nvz;
        }
        Console.WriteLine("  [info] per-step worst axis gap over 200 steps: "
            + (worst * 1000.0).ToString("F3") + " mm");
        if (worst * 1000.0 > 1.0)
            return Fail("per-step gap exceeds 1 mm: " + (worst * 1000.0).ToString("F3") + " mm");
        return 0;
    }

    private static int Sqrt()
    {
        var rng = new Random(1234);
        for (int i = 0; i <= 1000; i++)
        {
            ulong want = (ulong)i * (ulong)i;
            if (SimBallistics.ISqrt(want) != (ulong)i)
                return Fail("isqrt square mismatch at " + i);
        }
        byte[] buf = new byte[8];
        for (int i = 0; i < 200; i++)
        {
            rng.NextBytes(buf);
            ulong v = BitConverter.ToUInt64(buf, 0);
            ulong got = SimBallistics.ISqrt(v);
            ulong approx = (ulong)Math.Sqrt((double)v);
            ulong d = got > approx ? got - approx : approx - got;
            if (d > 1)
                return Fail("isqrt strays from double sqrt at " + v);
            if (got * got > v || (got + 1) * (got + 1) <= v)
                return Fail("isqrt not the floor at " + v);
        }
        return 0;
    }

    private static int Solver(string tag, float ox, float oy, float oz,
        float tx, float tz, float speed, float drag)
    {
        float fvx, fvy, fvz;
        Ballistics.SolveLaunch(ox, oy, oz, tx, tz, 0f, speed, drag, out fvx, out fvy, out fvz);
        float ffix, ffiz;
        Ballistics.TimeToImpact(ox, oy, oz, fvx, fvy, fvz, drag, 0f, out ffix, out ffiz);
        long dq = SimBallistics.DragQ(drag);
        long ivx, ivy, ivz;
        SimBallistics.SolveLaunch(Um(ox), Um(oy), Um(oz), Um(tx), Um(tz), 0L,
            Um(speed), dq, out ivx, out ivy, out ivz);
        long iix, iiz;
        SimBallistics.TimeToImpact(Um(ox), Um(oy), Um(oz), ivx, ivy, ivz, dq, 0L, out iix, out iiz);
        double fmiss = Math.Sqrt(Math.Pow(ffix - tx, 2.0) + Math.Pow(ffiz - tz, 2.0));
        double imiss = Math.Sqrt(Math.Pow(iix / 1000000.0 - tx, 2.0) + Math.Pow(iiz / 1000000.0 - tz, 2.0));
        double gap = Math.Sqrt(Math.Pow(ffix - iix / 1000000.0, 2.0) + Math.Pow(ffiz - iiz / 1000000.0, 2.0));
        Console.WriteLine("  [info] " + tag + ": float miss=" + fmiss.ToString("F3")
            + " m int miss=" + imiss.ToString("F3") + " m gap=" + gap.ToString("F3") + " m");
        if (imiss > 0.05)
            return Fail(tag + " integer solver misses by " + imiss.ToString("F3") + " m");
        if (gap > 0.02)
            return Fail(tag + " solver gap " + gap.ToString("F3") + " m exceeds 0.02 m");
        return 0;
    }

    private static int SolverTwin()
    {
        long dq = SimBallistics.DragQ(1e-4f);
        long a1x, a1y, a1z, a2x, a2y, a2z;
        SimBallistics.SolveLaunch(0L, 2000000L, 0L, 300000000L, 0L, 0L, 250000000L, dq,
            out a1x, out a1y, out a1z);
        SimBallistics.SolveLaunch(0L, 2000000L, 0L, 300000000L, 0L, 0L, 250000000L, dq,
            out a2x, out a2y, out a2z);
        if (a1x != a2x || a1y != a2y || a1z != a2z)
            return Fail("integer solver is not repeatable");
        return 0;
    }

    private static int Twin()
    {
        long dq = SimBallistics.DragQ(1e-4f);
        long a1x, a1z, a2x, a2z;
        long t1 = SimBallistics.TimeToImpact(0L, 2000000L, 0L, 150000000L, 120000000L, 0L, dq, 0L,
            out a1x, out a1z);
        long t2 = SimBallistics.TimeToImpact(0L, 2000000L, 0L, 150000000L, 120000000L, 0L, dq, 0L,
            out a2x, out a2z);
        if (t1 != t2 || a1x != a2x || a1z != a2z)
            return Fail("integer trajectory is not repeatable");
        return 0;
    }

    private static int Fail(string message)
    {
        Console.WriteLine("  [FAIL] " + message);
        return 1;
    }
}
