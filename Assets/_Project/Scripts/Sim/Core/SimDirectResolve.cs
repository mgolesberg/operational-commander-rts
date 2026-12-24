using System;

namespace Sim.Core
{
    // Fixed-point port of the Runtime DirectFire ray traversal (ADR-001
    // Q1): slab body test, shot limit, CSR grid build, and the Amanatides
    // & Woo DDA walk, in millimeters with Q30 directions. Millimeter
    // quantization keeps every intermediate under 2^63 (the widest is a
    // millimeter span times 2^30); direction ulps are ~1e-9. Gameplay
    // clips Sim terrain before resolving bodies. The datum fallback
    // also supports standalone terrain-free traversal.
    // Per-shot stream order mirrors the float side exactly: one roll per
    // shot first, then traversal. Returns body, distance, and limit plus
    // the roll so the existing SimDirectFire finish step consumes them.
    public struct SimBody
    {
        public long x;
        public long z;
        public long hw;
        public long hl;
        public long baseY;
        public long topY;
        public long yawSinQ30;
        public long yawCosQ30;
    }

    public struct SimShot
    {
        public long ox;
        public long oy;
        public long oz; // millimeters (aim in micrometers rounds here)
        public long dx;
        public long dy;
        public long dz; // Q30 unit direction (see AimDirectionQ30)
        public long maxDistMm;
        public int excludeIndex;
    }

    public struct SimGrid
    {
        public long minX;
        public long minZ;
        public long cell;
        public int nx;
        public int nz;
        public long maxSmallR;
        public int[] cellStart;
        public int[] cellCursor;
        public int[] cellEntries;
        public int[] overflow;
        public int overflowCount;
    }

    public struct SimResolveHit
    {
        public int BodyIndex;
        public long DistanceMm;
        public long LimitMm;
        public long RollQ30;
    }

    public static class SimDirectResolve
    {
        public const long BruteThreshold = 20000;
        public const long MaxRayMm = 10000000L; // 10 km, like MaxRayDistanceM
        const long INF = 4000000000000000000L;
        const long QMULT = 1073741824L;

        static bool Slab(long o, long d, long lo, long hi, ref long tEnter, ref long tExit)
        {
            if (d == 0)
                return o >= lo && o <= hi;
            long t0 = checked((lo - o) * QMULT) / d;
            long t1 = checked((hi - o) * QMULT) / d;
            if (t0 > t1)
            {
                long tmp = t0;
                t0 = t1;
                t1 = tmp;
            }
            if (t0 > tEnter)
                tEnter = t0;
            if (t1 < tExit)
                tExit = t1;
            return tEnter <= tExit && tExit >= 0;
        }

        internal static long RayBodyT(SimShot shot, SimBody body, long baseY)
        {
            long x = shot.ox - body.x, z = shot.oz - body.z;
            long dx = shot.dx, dz = shot.dz;
            if (body.yawSinQ30 != 0)
            {
                long sin = body.yawSinQ30, cos = body.yawCosQ30;
                x = ((shot.ox - body.x) * cos - (shot.oz - body.z) * sin) / QMULT;
                z = ((shot.ox - body.x) * sin + (shot.oz - body.z) * cos) / QMULT;
                dx = (shot.dx * cos - shot.dz * sin) / QMULT;
                dz = (shot.dx * sin + shot.dz * cos) / QMULT;
            }
            long entry = 0;
            long exit = INF;
            if (Slab(x, dx, -body.hw, body.hw, ref entry, ref exit)
                && Slab(z, dz, -body.hl, body.hl, ref entry, ref exit)
                && Slab(shot.oy, shot.dy, baseY, baseY + body.topY, ref entry, ref exit))
                return entry;
            return -1;
        }

        internal static long ShotLimit(SimShot shot, long skyMm, bool useDatum)
        {
            long limit = shot.maxDistMm;
            if (limit > MaxRayMm)
                limit = MaxRayMm;
            if (useDatum && shot.dy < 0 && shot.oy > 0)
            {
                long t = checked((-shot.oy) * QMULT) / shot.dy;
                if (t < limit)
                    limit = t;
            }
            else if (useDatum && shot.dy < 0)
            {
                limit = 0;
            }
            if (shot.dy > 0)
            {
                long rise = skyMm - shot.oy;
                // Astronomical skies ride the INF ceiling like +infinity;
                // anything at or below ~8.6e9 mm divides exactly.
                if (rise <= 8589934591L)
                {
                    long t = checked(rise * QMULT) / shot.dy;
                    if (t < limit)
                        limit = t;
                }
            }
            if (limit < 0)
                limit = 0;
            return limit;
        }

        static bool TryBodyCells(SimBody body, SimGrid grid, long maxX, long maxZ,
            out int ix0, out int ix1, out int iz0, out int iz1, out long margin)
        {
            long halfX = body.hw, halfZ = body.hl;
            if (body.yawSinQ30 != 0)
            {
                long sin = Math.Abs(body.yawSinQ30), cos = Math.Abs(body.yawCosQ30);
                // Round outward to cover quantization in the local ray test.
                halfX = (body.hw * cos + body.hl * sin + QMULT - 1) / QMULT + 2;
                halfZ = (body.hw * sin + body.hl * cos + QMULT - 1) / QMULT + 2;
            }
            margin = Math.Max(halfX, halfZ);
            ix0 = ix1 = iz0 = iz1 = 0;
            if (margin * 2 > grid.cell || body.x - halfX < grid.minX || body.x + halfX > maxX ||
                body.z - halfZ < grid.minZ || body.z + halfZ > maxZ)
                return false;
            ix0 = (int)((body.x - halfX - grid.minX) / grid.cell);
            ix1 = Math.Min(grid.nx - 1, (int)((body.x + halfX - grid.minX) / grid.cell));
            iz0 = (int)((body.z - halfZ - grid.minZ) / grid.cell);
            iz1 = Math.Min(grid.nz - 1, (int)((body.z + halfZ - grid.minZ) / grid.cell));
            return true;
        }

        public static void BuildGrid(SimBody[] bodies, int bodyCount, ref SimGrid grid)
        {
            int cells = grid.nx * grid.nz;
            for (int i = 0; i <= cells; i++)
                grid.cellStart[i] = 0;
            grid.overflowCount = 0;
            grid.maxSmallR = 0;
            long maxX = grid.minX + grid.nx * grid.cell;
            long maxZ = grid.minZ + grid.nz * grid.cell;
            for (int b = 0; b < bodyCount; b++)
            {
                SimBody body = bodies[b];
                if (!TryBodyCells(body, grid, maxX, maxZ, out int ix0, out int ix1, out int iz0, out int iz1, out long margin))
                {
                    grid.overflow[grid.overflowCount++] = b;
                    continue;
                }
                grid.maxSmallR = Math.Max(grid.maxSmallR, margin);
                for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                        grid.cellStart[ix + iz * grid.nx + 1]++;
            }
            for (int c = 0; c < cells; c++)
                grid.cellStart[c + 1] += grid.cellStart[c];
            Array.Copy(grid.cellStart, 0, grid.cellCursor, 0, cells);
            for (int b = 0; b < bodyCount; b++)
            {
                SimBody body = bodies[b];
                if (!TryBodyCells(body, grid, maxX, maxZ, out int ix0, out int ix1, out int iz0, out int iz1, out _))
                    continue;
                for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                        grid.cellEntries[grid.cellCursor[ix + iz * grid.nx]++] = b;
            }
        }

        // Origin plus direction times distance, exact: the high/low split
        // keeps the product under 2^63 for walks out to the slab exit.
        static long Advance(long oMm, long dQ, long tMm)
        {
            long hi = tMm >> 30;
            long lo = tMm - (hi << 30);
            return checked(oMm + hi * dQ + ((lo * dQ) >> 30));
        }

        static void GridShot(SimShot shot, SimBody[] bodies, long[] baseHeights,
            SimGrid grid, long limit, long skyMm, ref long bestT, ref int bestBody)
        {
            long maxX = grid.minX + grid.nx * grid.cell;
            long maxZ = grid.minZ + grid.nz * grid.cell;
            long tEnter = 0;
            long tExit = INF;
            if (!Slab(shot.ox, shot.dx, grid.minX, maxX, ref tEnter, ref tExit))
                return;
            if (!Slab(shot.oz, shot.dz, grid.minZ, maxZ, ref tEnter, ref tExit))
                return;
            long tCeil = INF;
            if (shot.dy > 0)
            {
                long rise = skyMm - shot.oy;
                if (rise < 0)
                    return;
                if (rise <= 8589934591L)
                    tCeil = checked(rise * QMULT) / shot.dy;
            }
            long px = Advance(shot.ox, shot.dx, tEnter);
            long pz = Advance(shot.oz, shot.dz, tEnter);
            int ix = (int)((px - grid.minX) / grid.cell);
            int iz = (int)((pz - grid.minZ) / grid.cell);
            if (ix < 0)
                ix = 0;
            else if (ix >= grid.nx)
                ix = grid.nx - 1;
            if (iz < 0)
                iz = 0;
            else if (iz >= grid.nz)
                iz = grid.nz - 1;
            int stepX = shot.dx > 0 ? 1 : -1;
            int stepZ = shot.dz > 0 ? 1 : -1;
            long adx = shot.dx < 0 ? -shot.dx : shot.dx;
            long adz = shot.dz < 0 ? -shot.dz : shot.dz;
            long tDeltaX = shot.dx != 0 ? checked(grid.cell * QMULT) / adx : INF;
            long tDeltaZ = shot.dz != 0 ? checked(grid.cell * QMULT) / adz : INF;
            long nextX = stepX > 0
                ? grid.minX + (ix + 1) * grid.cell
                : grid.minX + ix * grid.cell;
            long nextZ = stepZ > 0
                ? grid.minZ + (iz + 1) * grid.cell
                : grid.minZ + iz * grid.cell;
            long tMaxX = shot.dx != 0 ? checked((nextX - px) * QMULT) / shot.dx + tEnter : INF;
            long tMaxZ = shot.dz != 0 ? checked((nextZ - pz) * QMULT) / shot.dz + tEnter : INF;
            long margin = grid.maxSmallR;
            int guard = grid.nx + grid.nz + 2;
            for (int iter = 0; iter < guard; iter++)
            {
                int c = ix + iz * grid.nx;
                for (int e = grid.cellStart[c]; e < grid.cellStart[c + 1]; e++)
                {
                    int b = grid.cellEntries[e];
                    if (b == shot.excludeIndex)
                        continue;
                    long groundY = baseHeights != null ? baseHeights[b] : 0;
                    long t = RayBodyT(shot, bodies[b], groundY);
                    if (t >= 0 && t < limit && (t < bestT || (t == bestT && b < bestBody)))
                    {
                        bestT = t;
                        bestBody = b;
                    }
                }
                long nearestExit = tMaxX < tMaxZ ? tMaxX : tMaxZ;
                if (nearestExit > tCeil)
                    break;
                if (bestBody >= 0 && nearestExit > bestT + margin)
                    break;
                if (tMaxX < tMaxZ)
                {
                    ix += stepX;
                    if (ix < 0 || ix >= grid.nx)
                        break;
                    tMaxX += tDeltaX;
                }
                else
                {
                    iz += stepZ;
                    if (iz < 0 || iz >= grid.nz)
                        break;
                    tMaxZ += tDeltaZ;
                }
            }
        }

        static void TestBody(SimShot shot, SimBody[] bodies, long[] baseHeights,
            int b, long limit, ref long bestT, ref int bestBody)
        {
            if (b == shot.excludeIndex)
                return;
            long groundY = baseHeights != null ? baseHeights[b] : 0;
            long t = RayBodyT(shot, bodies[b], groundY);
            if (t >= 0 && t < limit && (t < bestT || (t == bestT && b < bestBody)))
            {
                bestT = t;
                bestBody = b;
            }
        }

        public static SimResolveHit ResolveBrute(SimShot shot, SimBody[] bodies,
            int bodyCount, long[] baseHeights, long skyMm, bool useDatum, ref SimXorShift rng)
        {
            SimResolveHit hit;
            hit.RollQ30 = rng.NextQ30();
            long limit = ShotLimit(shot, skyMm, useDatum);
            long bestT = INF;
            int bestBody = -1;
            for (int b = 0; b < bodyCount; b++)
                TestBody(shot, bodies, baseHeights, b, limit, ref bestT, ref bestBody);
            hit.BodyIndex = bestBody;
            hit.DistanceMm = bestBody >= 0 ? bestT : limit;
            hit.LimitMm = limit;
            return hit;
        }

        public static SimResolveHit ResolveGrid(SimShot shot, SimBody[] bodies,
            int bodyCount, long[] baseHeights, SimGrid grid,
            long skyMm, bool useDatum, ref SimXorShift rng)
        {
            SimResolveHit hit;
            hit.RollQ30 = rng.NextQ30();
            long limit = ShotLimit(shot, skyMm, useDatum);
            long bestT = INF;
            int bestBody = -1;
            for (int o = 0; o < grid.overflowCount; o++)
                TestBody(shot, bodies, baseHeights, grid.overflow[o], limit, ref bestT, ref bestBody);
            if (shot.dx == 0 && shot.dz == 0)
            {
                for (int b = 0; b < bodyCount; b++)
                    TestBody(shot, bodies, baseHeights, b, limit, ref bestT, ref bestBody);
            }
            else
            {
                GridShot(shot, bodies, baseHeights, grid, limit, skyMm, ref bestT, ref bestBody);
            }
            hit.BodyIndex = bestBody;
            hit.DistanceMm = bestBody >= 0 ? bestT : limit;
            hit.LimitMm = limit;
            return hit;
        }

        // Cost picker mirroring Resolve: brute force at or below the
        // threshold, grid above (built once for the batch).
        public static void Resolve(SimShot[] shots, int shotCount, SimBody[] bodies,
            int bodyCount, long[] baseHeights, ref SimGrid grid,
            long skyMm, bool useDatum, ref SimXorShift rng, SimResolveHit[] hits)
        {
            if ((long)shotCount * bodyCount <= BruteThreshold)
            {
                for (int s = 0; s < shotCount; s++)
                    hits[s] = ResolveBrute(shots[s], bodies, bodyCount, baseHeights,
                        skyMm, useDatum, ref rng);
            }
            else
            {
                BuildGrid(bodies, bodyCount, ref grid);
                for (int s = 0; s < shotCount; s++)
                    hits[s] = ResolveGrid(shots[s], bodies, bodyCount, baseHeights,
                        grid, skyMm, useDatum, ref rng);
            }
        }
    }
}
