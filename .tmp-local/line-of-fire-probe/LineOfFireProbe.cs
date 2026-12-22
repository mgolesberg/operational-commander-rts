using System;
using System.Diagnostics;
using OCP;
using Sim.Core;

internal static class LineOfFireProbe
{
    const uint Seed = 1234;
    const int Rays = 1000;
    const int CellMm = 12000;
    const int MapM = 10000;
    const int LaneCount = 40;

    static void Main()
    {
        CheckGameplay();
        CheckEdges();
        foreach (var (bodyCount, distance) in new[] { (1000, 300), (1000, 1500), (2000, 1500) })
            Measure(bodyCount, distance);
    }

    static void CheckGameplay()
    {
        foreach (float offset in new[] { 0f, 1f })
        {
            var sim = GameplaySim.Flat(128, 128, Seed, 3);
            var unit = new SpawnArgs
            {
                x = 20, z = 20, hp = 100000, radius = .25f, topY = 1.8f,
                slots = new[] { new SlotArgs {
                    damage = 1000, period = 1, maxRange = 100, traverseHalfRad = MathF.PI
                } }
            };
            sim.Spawn(unit);
            unit.slots = Array.Empty<SlotArgs>();
            unit.x += offset;
            unit.z = 40;
            int ally = sim.Spawn(unit);
            unit.side = 1;
            unit.x = 20;
            unit.z = 80;
            int target = sim.Spawn(unit);
            sim.Step();
            int allyHp = sim.View.HP(ally), targetHp = sim.View.HP(target);
            Require(sim.firedTotal == 1 && (offset == 0 ? allyHp < 100000 && targetHp == 100000 :
                allyHp == 100000 && targetHp < 100000), "current launch and interception");
            Console.WriteLine($"gameplay offset {offset} m: launches={sim.firedTotal}, ally HP={allyHp}, target HP={targetHp}");
        }
    }

    static SimGrid NewGrid(int count)
    {
        int edge = (MapM * 1000 + CellMm - 1) / CellMm;
        return new SimGrid
        {
            cell = CellMm, nx = edge, nz = edge,
            cellStart = new int[edge * edge + 1], cellCursor = new int[edge * edge],
            cellEntries = new int[count * 4], overflow = new int[count]
        };
    }

    static void CheckEdges()
    {
        var bodies = new[] {
            new SimBody { x = 11900, z = 30000, hw = 250, hl = 250, topY = 1800 },
            new SimBody { x = 11900, z = 20000, hw = 250, hl = 250, topY = 1800 }
        };
        var shot = Ray(11900, 10000, -1, 20);
        var grid = NewGrid(2);
        foreach (long offset in new[] { 249L, 251L, 749L, 751L })
        {
            bodies[1].x = shot.ox + offset;
            foreach (long pad in new[] { 0L, 500L })
            {
                bodies[1].hw = bodies[1].hl = 250 + pad;
                SimDirectResolve.BuildGrid(bodies, 2, ref grid);
                var rng = new SimXorShift(Seed);
                var brute = SimDirectResolve.ResolveBrute(shot, bodies, 2, null, 500000, false, ref rng);
                var indexed = SimDirectResolve.ResolveGrid(shot, bodies, 2, null, grid, 500000, false, ref rng);
                Require(brute.BodyIndex == (offset <= 250 + pad ? 1 : 0)
                    && brute.BodyIndex == indexed.BodyIndex && brute.DistanceMm == indexed.DistanceMm, "grid boundary");
            }
        }
        Console.WriteLine("grid/brute boundary: ally offsets 249/251/749/751 mm matched expected hits with both buffers");
    }

    static SimShot Ray(long x, long z, int shooter, int distance) => new SimShot
    {
        ox = x, oz = z, oy = 1000, dz = SimFixed.OneQ30,
        maxDistMm = 1000L * distance, excludeIndex = shooter
    };

    static void Measure(int count, int distance)
    {
        var random = new Random((int)Seed);
        var bodies = new SimBody[count];
        var shots = new SimShot[Rays];
        var targets = new int[Rays];
        var friendly = new bool[count];
        for (int lane = 0; lane < LaneCount; ++lane)
        {
            long x = 4000000 + lane * 24000;
            long z = 4000000 + random.Next(0, 12000);
            int index = lane * 2;
            bodies[index] = new SimBody { x = x, z = z, hw = 250, hl = 250, topY = 1800 };
            friendly[index] = true;
            bodies[index + 1] = new SimBody { x = x, z = z + distance * 1000L, hw = 250, hl = 250, topY = 1800 };
        }

        for (int i = LaneCount * 2; i < count; ++i)
        {
            bool vehicle = i % 5 == 0;
            SimDirectAim.SinCosFull(random.Next(-180000000, 180000000), out long sin, out long cos);
            bodies[i] = new SimBody
            {
                x = random.Next(3995000, 4960000),
                z = random.Next(4000000, 4012000 + distance * 1000),
                hw = vehicle ? 1500 : 250, hl = vehicle ? 2500 : 250,
                topY = vehicle ? 2500 : 1800, yawSinQ30 = sin, yawCosQ30 = cos
            };
            friendly[i] = (i & 1) == 0;
        }

        for (int i = 0; i < Rays; ++i)
        {
            int shooter = random.Next(LaneCount) * 2;
            shots[i] = Ray(bodies[shooter].x + random.Next(-200, 201), bodies[shooter].z, shooter, distance);
            targets[i] = shooter + 1;
        }

        var padded = new SimBody[count];
        var bareGrid = NewGrid(count);
        var padGrid = NewGrid(count);
        void BuildPadded()
        {
            Array.Copy(bodies, padded, count);
            for (int i = 0; i < count; ++i)
            {
                if (!friendly[i]) continue;
                padded[i].hw += 500;
                padded[i].hl += 500;
            }
            SimDirectResolve.BuildGrid(padded, count, ref padGrid);
        }

        SimDirectResolve.BuildGrid(bodies, count, ref bareGrid);
        BuildPadded();
        for (int mode = 0; mode < 2; ++mode)
        {
            var geometry = mode == 0 ? bodies : padded;
            var grid = mode == 0 ? bareGrid : padGrid;
            var rng = new SimXorShift(Seed);
            int blocked = 0, ally = 0;
            for (int i = 0; i < Rays; ++i)
            {
                var a = SimDirectResolve.ResolveBrute(shots[i], geometry, count, null, 500000, false, ref rng);
                var b = SimDirectResolve.ResolveGrid(shots[i], geometry, count, null, grid, 500000, false, ref rng);
                Require(a.BodyIndex >= 0 && a.BodyIndex == b.BodyIndex && a.DistanceMm == b.DistanceMm,
                    "benchmark grid/brute parity");
                if (a.BodyIndex == targets[i]) continue;
                blocked++;
                if (friendly[a.BodyIndex]) ally++;
            }
            Console.WriteLine($"{count} bodies, {distance} m, pad={mode * 500} mm: {blocked}/{Rays} blocked, {ally} by allies");
        }

        int Check(bool indexed, bool pad)
        {
            var geometry = pad ? padded : bodies;
            var grid = pad ? padGrid : bareGrid;
            var rng = new SimXorShift(Seed);
            int checksum = 0;
            foreach (var shot in shots)
            {
                var hit = indexed
                    ? SimDirectResolve.ResolveGrid(shot, geometry, count, null, grid, 500000, false, ref rng)
                    : SimDirectResolve.ResolveBrute(shot, geometry, count, null, 500000, false, ref rng);
                checksum += hit.BodyIndex;
            }
            return checksum;
        }

        var cases = new (string Label, Action Run, int Batches)[] {
            ("brute", () => Require(Check(false, false) > 0, "brute timing"), 10),
            ("brute padded", () => Require(Check(false, true) > 0, "padded brute timing"), 10),
            ("grid", () => Require(Check(true, false) > 0, "grid timing"), 80),
            ("grid padded", () => Require(Check(true, true) > 0, "padded grid timing"), 80),
            ("grid build", () => SimDirectResolve.BuildGrid(bodies, count, ref bareGrid), 20),
            ("grid build + pad", BuildPadded, 20)
        };
        var samples = new double[cases.Length, 9];
        for (int sample = -2; sample < 9; ++sample)
        {
            for (int k = 0; k < cases.Length; ++k)
            {
                int index = (k + sample + 2) % cases.Length;
                var (_, run, batches) = cases[index];
                long start = Stopwatch.GetTimestamp();
                for (int batch = 0; batch < batches; ++batch)
                    run();
                if (sample >= 0)
                    samples[index, sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / batches;
            }
        }
        for (int i = 0; i < cases.Length; ++i)
        {
            var values = new double[9];
            for (int s = 0; s < values.Length; ++s)
                values[s] = samples[i, s];
            Array.Sort(values);
            Console.WriteLine($"  {cases[i].Label,-18} median {values[4]:F3} ms (range {values[0]:F3}-{values[8]:F3})");
        }
    }

    static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
    }
}
