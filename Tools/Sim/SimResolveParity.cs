using System;
using OCP;
using Sim.Core;

// ADR-001 Q1 traversal slice: the integer slab body test, shot limit,
// CSR grid build, and DDA walk must pick the same body as the float
// brute/grid resolvers with millimeter distances, on equal streams.
// Both traversal paths use the same seed-1234 Sim terrain surface.
internal static class SimResolveParity
{
    private static readonly SimTerrainAuthority.CenteredRange Terrain = new SimTerrainAuthority.CenteredRange(true);

    private static SimShot Clip(SimShot shot, DirectShot source)
    {
        float distance = Terrain.FirstBlocker(source, source.maxDistance);
        if (!float.IsPositiveInfinity(distance))
            shot.maxDistMm = Math.Min(shot.maxDistMm, Mm(distance));
        return shot;
    }

    internal static int Run()
    {
        int failures = 0;
        failures += Scripted();
        failures += Sweep();
        failures += Picker();
        failures += Twin();
        Console.WriteLine(failures == 0 ? "SIMRESOLVE OK" : "SIMRESOLVE FAILURES: " + failures);
        return failures;
    }

    private static long Mm(float m)
    {
        return (long)Math.Round((double)m * 1000.0);
    }

    private static long Q(float d)
    {
        return (long)Math.Round((double)d * 1073741824.0);
    }

    private static int Fail(string msg)
    {
        Console.WriteLine("  [FAIL] " + msg);
        return 1;
    }

    private struct FBody
    {
        public long x, z, hw, hl, top;
    }

    private static FBody[] Bodies()
    {
        return new FBody[]
        {
            new FBody { x = 5000, z = 5000, hw = 250, hl = 250, top = 1800 },
            new FBody { x = 10000, z = 5000, hw = 1500, hl = 2500, top = 2500 },
            new FBody { x = -500, z = 5000, hw = 250, hl = 250, top = 1800 },
            new FBody { x = 15000, z = 12000, hw = 250, hl = 250, top = 8000 },
            new FBody { x = 8000, z = 15000, hw = 1000, hl = 500, top = 1200 },
            new FBody { x = 4000, z = 8000, hw = 250, hl = 250, top = 1800 },
        };
    }

    private static CombatBody[] ToCombat(FBody[] fb)
    {
        var bodies = new CombatBody[fb.Length];
        for (int i = 0; i < fb.Length; i++)
        {
            bodies[i].x = fb[i].x / 1000f;
            bodies[i].z = fb[i].z / 1000f;
            bodies[i].halfWidth = fb[i].hw / 1000f;
            bodies[i].halfLength = fb[i].hl / 1000f;
            bodies[i].topY = fb[i].top / 1000f;
        }
        return bodies;
    }

    private static SimBody[] ToSim(FBody[] fb)
    {
        var bodies = new SimBody[fb.Length];
        for (int i = 0; i < fb.Length; i++)
        {
            bodies[i].x = fb[i].x;
            bodies[i].z = fb[i].z;
            bodies[i].hw = fb[i].hw;
            bodies[i].hl = fb[i].hl;
            bodies[i].baseY = 0;
            bodies[i].topY = fb[i].top;
        }
        return bodies;
    }

    private struct FShot
    {
        public string tag;
        public long ox, oy, oz;
        public float dx, dy, dz;
        public float maxDist;
        public int exclude;
        public float sky;
    }

    private static void Norm(ref float dx, ref float dy, ref float dz)
    {
        float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        dx /= len;
        dy /= len;
        dz /= len;
    }

    private static FShot[] Shots()
    {
        float ax = 1f, ay = 0f, az = 0f;
        float bx = 1f, by = 0.5f, bz = 0f;
        Norm(ref bx, ref by, ref bz);
        float cx = 1f, cy = 0f, cz = 1f;
        Norm(ref cx, ref cy, ref cz);
        return new FShot[]
        {
            new FShot { tag = "level hit", ox = -5000, oy = 1500, oz = 5000, dx = ax, dy = ay, dz = az, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "level miss", ox = -5000, oy = 1500, oz = 9000, dx = ax, dy = ay, dz = az, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "vertical hit", ox = 5000, oy = 5000, oz = 5000, dx = 0f, dy = -1f, dz = 0f, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "vertical miss", ox = 9000, oy = 5000, oz = 9000, dx = 0f, dy = -1f, dz = 0f, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "buried", ox = 5000, oy = -500, oz = 5000, dx = 0f, dy = -1f, dz = 0f, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "sky clip", ox = 0, oy = 1500, oz = 5000, dx = bx, dy = by, dz = bz, maxDist = 30f, exclude = -1, sky = 3f },
            new FShot { tag = "exclude self", ox = -5000, oy = 1500, oz = 5000, dx = ax, dy = ay, dz = az, maxDist = 30f, exclude = 2, sky = float.PositiveInfinity },
            new FShot { tag = "range clip", ox = -5000, oy = 1500, oz = 5000, dx = ax, dy = ay, dz = az, maxDist = 4f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "diagonal entry", ox = -5000, oy = 1500, oz = -5000, dx = cx, dy = 0f, dz = cz, maxDist = 40f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "tall down", ox = 15000, oy = 9000, oz = 12000, dx = 0f, dy = -1f, dz = 0f, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "inside body", ox = 5000, oy = 1000, oz = 5000, dx = ax, dy = ay, dz = az, maxDist = 30f, exclude = -1, sky = float.PositiveInfinity },
            new FShot { tag = "infinite range", ox = -5000, oy = 1500, oz = 5000, dx = ax, dy = ay, dz = az, maxDist = float.PositiveInfinity, exclude = -1, sky = float.PositiveInfinity },
        };
    }

    private static DirectShot ToDirect(FShot s)
    {
        DirectShot shot = default(DirectShot);
        shot.ox = s.ox / 1000f;
        shot.oy = s.oy / 1000f;
        shot.oz = s.oz / 1000f;
        shot.dx = s.dx;
        shot.dy = s.dy;
        shot.dz = s.dz;
        shot.maxDistance = s.maxDist;
        shot.baseDamage = 10000;
        shot.excludeIndex = s.exclude;
        shot.domain = DirectFireDomain.Infantry;
        return shot;
    }

    private static SimShot ToSimShot(FShot s)
    {
        SimShot shot;
        shot.ox = s.ox;
        shot.oy = s.oy;
        shot.oz = s.oz;
        shot.dx = Q(s.dx);
        shot.dy = Q(s.dy);
        shot.dz = Q(s.dz);
        shot.maxDistMm = float.IsPositiveInfinity(s.maxDist) ? 10000000L : Mm(s.maxDist);
        shot.excludeIndex = s.exclude;
        return shot;
    }

    private static long SkyMm(float sky)
    {
        return float.IsPositiveInfinity(sky) ? 4000000000000L : Mm(sky);
    }

    private static DirectFire.DirectGrid NewFloatGrid()
    {
        DirectFire.DirectGrid grid;
        grid.minX = 0f;
        grid.minZ = 0f;
        grid.cellSize = 2f;
        grid.nx = 10;
        grid.nz = 10;
        grid.maxSmallRadius = 0f;
        grid.cellStart = new int[10 * 10 + 1];
        grid.cellCursor = new int[10 * 10];
        grid.cellEntries = new int[4 * 6];
        grid.overflow = new int[6];
        grid.overflowCount = 0;
        return grid;
    }

    private static SimGrid NewSimGrid()
    {
        SimGrid grid;
        grid.minX = 0L;
        grid.minZ = 0L;
        grid.cell = 2000L;
        grid.nx = 10;
        grid.nz = 10;
        grid.maxSmallR = 0L;
        grid.cellStart = new int[10 * 10 + 1];
        grid.cellCursor = new int[10 * 10];
        grid.cellEntries = new int[4 * 6];
        grid.overflow = new int[6];
        grid.overflowCount = 0;
        return grid;
    }

    private static int CheckShot(FShot s, CombatBody[] fb, SimBody[] sb,
        ref XorShift frng, ref SimXorShift srng,
        ref DirectFire.DirectGrid fgrid, SimGrid sgrid,
        ref long worstDistUm, ref int flips)
    {
        var ds = ToDirect(s);
        var ss = Clip(ToSimShot(s), ds);
        // Struct copies run the grid walk from the same stream position
        // as the brute walk (both draw one roll first, then use none).
        var frngPre = frng;
        var srngPre = srng;
        var fshots = new DirectShot[] { ds };
        var fhits = new DirectHit[1];
        DirectFire.ResolveBrute(fshots, 1, fb, fb.Length, null, null, 0f,
            null, null, ref frng, fhits, s.sky, Terrain);
        var fshots2 = new DirectShot[] { ds };
        var fhits2 = new DirectHit[1];
        var frngGrid = frngPre;
        DirectFire.ResolveGrid(fshots2, 1, fb, fb.Length, null, null, 0f,
            null, null, ref fgrid, ref frngGrid, fhits2, s.sky, Terrain);
        if (fhits2[0].bodyIndex != fhits[0].bodyIndex)
        {
            Console.WriteLine("  [info] float brute/grid disagree on " + s.tag);
            return Fail("float paths disagree");
        }
        SimResolveHit ib = SimDirectResolve.ResolveBrute(ss, sb, sb.Length,
            null, SkyMm(s.sky), false, ref srng);
        var srngGrid = srngPre;
        SimResolveHit ig = SimDirectResolve.ResolveGrid(ss, sb, sb.Length,
            null, sgrid, SkyMm(s.sky), false, ref srngGrid);
        if (ig.BodyIndex != ib.BodyIndex || ig.DistanceMm != ib.DistanceMm
            || ig.LimitMm != ib.LimitMm || ig.RollQ30 != ib.RollQ30)
        {
            Console.WriteLine("  [info] int brute/grid disagree on " + s.tag);
            return Fail("int paths disagree");
        }
        long distUm = Math.Abs((long)(fhits[0].distance * 1000000f) - ib.DistanceMm * 1000L);
        if (fhits[0].bodyIndex != ib.BodyIndex)
        {
            flips++;
            Console.WriteLine("  [info] flip " + s.tag + " float=" + fhits[0].bodyIndex
                + " int=" + ib.BodyIndex);
        }
        if (distUm > worstDistUm)
            worstDistUm = distUm;
        long floatRollQ = (long)((double)fhits[0].damageRoll * 1073741824.0);
        if (floatRollQ != ib.RollQ30)
        {
            Console.WriteLine("  [info] roll " + s.tag + " float=" + floatRollQ + " int=" + ib.RollQ30);
            return Fail("stream diverges");
        }
        Console.WriteLine("  [info] " + s.tag + " body f=" + fhits[0].bodyIndex
            + " i=" + ib.BodyIndex + " distUm=" + distUm);
        return 0;
    }

    private static int Scripted()
    {
        var fb = ToCombat(Bodies());
        var sb = ToSim(Bodies());
        var fgrid = NewFloatGrid();
        DirectFire.BuildGrid(fb, fb.Length, ref fgrid);
        var sgrid = NewSimGrid();
        SimDirectResolve.BuildGrid(sb, sb.Length, ref sgrid);
        Console.WriteLine("  [info] overflow f=" + fgrid.overflowCount + " i=" + sgrid.overflowCount
            + " smallR f=" + fgrid.maxSmallRadius + " i=" + sgrid.maxSmallR);
        if (fgrid.overflowCount != sgrid.overflowCount)
            return Fail("overflow sets differ");
        if (Math.Abs(fgrid.maxSmallRadius * 1000f - sgrid.maxSmallR) > 1f)
            return Fail("small radius differs");
        var frng = new XorShift(1234u);
        var srng = new SimXorShift(1234u);
        long worstDistUm = 0;
        int flips = 0;
        foreach (var s in Shots())
        {
            int r = CheckShot(s, fb, sb, ref frng, ref srng,
                ref fgrid, sgrid, ref worstDistUm, ref flips);
            if (r != 0)
                return r;
        }
        Console.WriteLine("  [info] scripted worst distUm=" + worstDistUm + " flips=" + flips);
        if (flips > 0)
            return Fail("body flips");
        if (worstDistUm > 2000)
            return Fail("distance diverges");
        return 0;
    }

    private static int Sweep()
    {
        var fr = new Random(1234);
        const int nb = 12;
        var fb = new FBody[nb];
        for (int i = 0; i < nb; i++)
        {
            fb[i].x = fr.Next(-5000, 45000);
            fb[i].z = fr.Next(-5000, 45000);
            fb[i].hw = fr.Next(1, 7) * 250;
            fb[i].hl = fr.Next(1, 7) * 250;
            fb[i].top = fr.Next(4, 13) * 250;
        }
        var cb = ToCombat(fb);
        var sb = ToSim(fb);
        var fgrid = NewFloatGrid();
        fgrid.nx = 20;
        fgrid.nz = 20;
        fgrid.cellStart = new int[20 * 20 + 1];
        fgrid.cellCursor = new int[20 * 20];
        fgrid.cellEntries = new int[4 * nb];
        fgrid.overflow = new int[nb];
        DirectFire.BuildGrid(cb, nb, ref fgrid);
        var sgrid = NewSimGrid();
        sgrid.nx = 20;
        sgrid.nz = 20;
        sgrid.cellStart = new int[20 * 20 + 1];
        sgrid.cellCursor = new int[20 * 20];
        sgrid.cellEntries = new int[4 * nb];
        sgrid.overflow = new int[nb];
        SimDirectResolve.BuildGrid(sb, nb, ref sgrid);
        if (fgrid.overflowCount != sgrid.overflowCount)
            return Fail("sweep overflow sets differ");
        var frng = new XorShift(1234u);
        var srng = new SimXorShift(1234u);
        const int trials = 2000;
        long worstDistUm = 0;
        int flips = 0;
        int gridFlips = 0;
        for (int i = 0; i < trials; i++)
        {
            float ox = fr.Next(-5000, 45000) / 1000f;
            float oy = fr.Next(0, 6000) / 1000f;
            float oz = fr.Next(-5000, 45000) / 1000f;
            float dx = (float)(fr.NextDouble() * 2 - 1);
            float dy = (float)(fr.NextDouble() * 2 - 1);
            float dz = (float)(fr.NextDouble() * 2 - 1);
            float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 1e-6f)
            {
                dx = 1f;
                dy = 0f;
                dz = 0f;
                len = 1f;
            }
            dx /= len;
            dy /= len;
            dz /= len;
            float maxD = (i % 3 == 0) ? 5f : 30f;
            int excl = fr.Next(0, 5) - 1;
            float sky = (i % 5 == 0) ? 8f : float.PositiveInfinity;
            DirectShot ds = default(DirectShot);
            ds.ox = ox;
            ds.oy = oy;
            ds.oz = oz;
            ds.dx = dx;
            ds.dy = dy;
            ds.dz = dz;
            ds.maxDistance = maxD;
            ds.baseDamage = 10000;
            ds.excludeIndex = excl;
            ds.domain = DirectFireDomain.Infantry;
            SimShot ss;
            ss.ox = (long)Math.Round(ox * 1000.0);
            ss.oy = (long)Math.Round(oy * 1000.0);
            ss.oz = (long)Math.Round(oz * 1000.0);
            ss.dx = Q(dx);
            ss.dy = Q(dy);
            ss.dz = Q(dz);
            ss.maxDistMm = Mm(maxD);
            ss.excludeIndex = excl;
            ss = Clip(ss, ds);
            var frngPre = frng;
            var srngPre = srng;
            var fshots = new DirectShot[] { ds };
            var fhits = new DirectHit[1];
            DirectFire.ResolveBrute(fshots, 1, cb, nb, null, null, 0f,
                null, null, ref frng, fhits, sky, Terrain);
            var fshots2 = new DirectShot[] { ds };
            var fhits2 = new DirectHit[1];
            var frngGrid = frngPre;
            DirectFire.ResolveGrid(fshots2, 1, cb, nb, null, null, 0f,
                null, null, ref fgrid, ref frngGrid, fhits2, sky, Terrain);
            if (fhits2[0].bodyIndex != fhits[0].bodyIndex)
            {
                Console.WriteLine("  [info] float brute/grid disagree at shot " + i);
                return Fail("float paths disagree");
            }
            SimResolveHit ib = SimDirectResolve.ResolveBrute(ss, sb, nb,
                null, SkyMm(sky), false, ref srng);
            var srngGrid = srngPre;
            SimResolveHit ig = SimDirectResolve.ResolveGrid(ss, sb, nb,
                null, sgrid, SkyMm(sky), false, ref srngGrid);
            if (ig.BodyIndex != ib.BodyIndex || ig.DistanceMm != ib.DistanceMm
                || ig.LimitMm != ib.LimitMm || ig.RollQ30 != ib.RollQ30)
                gridFlips++;
            if (fhits[0].bodyIndex != ib.BodyIndex)
            {
                flips++;
                if (flips < 5)
                    Console.WriteLine("  [info] flip shot " + i + " float=" + fhits[0].bodyIndex
                        + " int=" + ib.BodyIndex + " dist f=" + fhits[0].distance.ToString("F4")
                        + " i=" + ib.DistanceMm);
            }
            long gap = Math.Abs((long)(fhits[0].distance * 1000000f) - ib.DistanceMm * 1000L);
            if (gap > worstDistUm)
                worstDistUm = gap;
            long frollQ = (long)((double)fhits[0].damageRoll * 1073741824.0);
            if (frollQ != ib.RollQ30)
                return Fail("stream diverges");
        }
        Console.WriteLine("  [info] sweep worst distUm=" + worstDistUm + " flips=" + flips
            + " gridFlips=" + gridFlips);
        if (flips > 0 || gridFlips > 0)
            return Fail("resolve flips");
        if (worstDistUm > 2000)
            return Fail("distance diverges");
        return 0;
    }

    private static int Picker()
    {
        // Below threshold both sides brute-force; above both grid.
        var fr = new Random(77);
        const int nb = 600;
        var fb = new FBody[nb];
        for (int i = 0; i < nb; i++)
        {
            fb[i].x = fr.Next(0, 40000);
            fb[i].z = fr.Next(0, 40000);
            fb[i].hw = 250;
            fb[i].hl = 250;
            fb[i].top = 1800;
        }
        var cb = ToCombat(fb);
        var sb = ToSim(fb);
        const int ns = 40;
        var dsArr = new DirectShot[ns];
        var ssArr = new SimShot[ns];
        for (int i = 0; i < ns; i++)
        {
            dsArr[i].ox = -1000f;
            dsArr[i].oy = 1500f;
            dsArr[i].oz = 20000f;
            dsArr[i].dx = 1f;
            dsArr[i].dy = 0f;
            dsArr[i].dz = 0f;
            dsArr[i].maxDistance = 50000f;
            dsArr[i].baseDamage = 10000;
            dsArr[i].excludeIndex = -1;
            dsArr[i].domain = DirectFireDomain.Infantry;
            ssArr[i].ox = -1000000L;
            ssArr[i].oy = 1500000L;
            ssArr[i].oz = 20000000L;
            ssArr[i].dx = 1073741824L;
            ssArr[i].dy = 0L;
            ssArr[i].dz = 0L;
            ssArr[i].maxDistMm = 50000000L;
            ssArr[i].excludeIndex = -1;
            ssArr[i] = Clip(ssArr[i], dsArr[i]);
        }
        var frng = new XorShift(5u);
        var srng = new SimXorShift(5u);
        var fhits = new DirectHit[ns];
        var fgrid = NewFloatGrid();
        fgrid.nx = 20;
        fgrid.nz = 20;
        fgrid.cellSize = 2f;
        fgrid.minX = 0f;
        fgrid.minZ = 0f;
        fgrid.cellStart = new int[401];
        fgrid.cellCursor = new int[400];
        fgrid.cellEntries = new int[4 * nb];
        fgrid.overflow = new int[nb];
        DirectFire.Resolve(dsArr, ns, cb, nb, null, null, 0f, null, null,
            ref fgrid, ref frng, fhits, float.PositiveInfinity, Terrain);
        var sgrid = NewSimGrid();
        sgrid.nx = 20;
        sgrid.nz = 20;
        sgrid.cellStart = new int[401];
        sgrid.cellCursor = new int[400];
        sgrid.cellEntries = new int[4 * nb];
        sgrid.overflow = new int[nb];
        var ihits = new SimResolveHit[ns];
        SimDirectResolve.Resolve(ssArr, ns, sb, nb, null, ref sgrid,
            4000000000000L, false, ref srng, ihits);
        for (int i = 0; i < ns; i++)
        {
            if (fhits[i].bodyIndex != ihits[i].BodyIndex)
                return Fail("picker bodies differ");
            long gap = Math.Abs((long)(fhits[i].distance * 1000000f) - ihits[i].DistanceMm * 1000L);
            if (gap > 2000)
                return Fail("picker distance differs");
        }
        Console.WriteLine("  [info] picker 40x600 grid bodies agree, worst within 2 mm");
        return 0;
    }

    private static int Twin()
    {
        var sb = ToSim(Bodies());
        var sgrid = NewSimGrid();
        SimDirectResolve.BuildGrid(sb, sb.Length, ref sgrid);
        var a = new SimXorShift(99u);
        var b = new SimXorShift(99u);
        var shots = Shots();
        for (int i = 0; i < shots.Length; i++)
        {
            SimShot s = Clip(ToSimShot(shots[i]), ToDirect(shots[i]));
            SimResolveHit ha = SimDirectResolve.ResolveGrid(s, sb, sb.Length,
                null, sgrid, SkyMm(shots[i].sky), false, ref a);
            SimResolveHit hb = SimDirectResolve.ResolveGrid(s, sb, sb.Length,
                null, sgrid, SkyMm(shots[i].sky), false, ref b);
            if (ha.BodyIndex != hb.BodyIndex || ha.DistanceMm != hb.DistanceMm
                || ha.LimitMm != hb.LimitMm || ha.RollQ30 != hb.RollQ30)
                return Fail("integer twin not repeatable");
        }
        Console.WriteLine("  [info] twin repeatable over scripted shots");
        return 0;
    }
}
