// Direct Weapons (DW) resolution. Pure C#: no UnityEngine, no allocations,
// no LINQ. Infantry skip the flanking sim (FlankMemory): they die too fast
// for crossfire bonuses to matter; only vehicles keep flank memory.
// Faithful to ocp-rts-notes/Direct Weapons.md: a shot is a ray from
// the muzzle through the aim point, extended to the weapon's max range. The
// first object hit wins: a unit/building takes baseDamage * U(0.5, 1.5) and
// terrain (or nothing) takes nothing. Tracer colors live in
// DirectFireTracer.cs (Unity-side); everything here runs anywhere,
// including a headless benchmark. C# 9 only (Unity 6).
using System;

namespace OCP
{
    public enum DirectFireDomain : byte { Infantry, Vehicle, Shrapnel, Aircraft }

    // Axis-aligned hitbox centered on XZ and standing on the unit base height.
    public struct CombatBody
    {
        public float x;
        public float z;
        public float halfWidth; // world X
        public float halfLength; // world Z
        public float topY; // height
    }

    // Facing + frontal armor, parallel to bodies[] by index. Deliberately
    // NOT folded into CombatBody: that struct is scanned for every body
    // each shot tests, while armor is read only when a shot HITS, so
    // misses pay nothing. Zero-initialized = unarmored (skipped).
    // Facing is stored as components (not yaw) so hits cost no trig.
    public struct BodyArmor
    {
        public const float FrontalArmorMin = 0.5f;
        public const float FrontalArmorMax = 0.9f;
        public float fx; // unit facing x (sin of yaw)
        public float fz; // unit facing z (cos of yaw)
        public float minReduction; // e.g. 0.25
        public float maxReduction; // e.g. 0.50, >= min
        public int directArmor; // flat points subtracted from every direct hit (all units)
        public int blastArmor; // stored for F-003 overpressure; not resolved here

        public static BodyArmor FromYaw(float yaw, float minReduction, float maxReduction)
        {
            BodyArmor armor;
            armor.fx = MathF.Sin(yaw);
            armor.fz = MathF.Cos(yaw);
            armor.minReduction = minReduction;
            armor.maxReduction = maxReduction;
            armor.directArmor = 0; // filled by the caller (OrderBook Tick)
            armor.blastArmor = 0;
            return armor;
        }
    }

    public struct DirectShot
    {
        public float ox;
        public float oy;
        public float oz; // muzzle
        public float dx;
        public float dy;
        public float dz; // NORMALIZED aim direction (see AimDirection)
        public float maxDistance; // weapon maximum_range_m (or +inf)
        public float baseDamage; // weapon damage_per_hit
        public int excludeIndex; // firer's own body index (-1 = none)
        public float coverMultiplier; // 1 = cover rules not designed yet
        public DirectFireDomain domain; // tracer color only
    }

    public struct DirectHit
    {
        public int bodyIndex; // unit/building, or -1 for terrain/miss
        public float damage; // 0 for terrain/miss
        internal float damageRoll;
        internal bool penetrated; // positive damage before the armor chip floor
        public float distance;
    }

    // Deterministic allocation-free RNG (xorshift32). One roll per shot
    // plus one per frontal-armor hit, all consumed in shot order, so
    // replays are bit-exact. In-stream outputs are clean, but fresh
    // sequential seeds correlate badly: derive every stream via MixSeed.
    public struct XorShift
    {
        uint state;

        public XorShift(uint seed)
        {
            state = seed != 0 ? seed : 1u;
        }

        // Integer mixer (MurmurHash3 fmix32): turns sequential stream ids
        // into decorrelated seeds. A permutation, so distinct inputs stay
        // distinct. Same input = same seed = same stream, always.
        public static uint MixSeed(uint seed)
        {
            var z = seed + 0x9E3779B9u;
            z = (z ^ (z >> 15)) * 0x85EBCA6Bu;
            z = (z ^ (z >> 13)) * 0xC2B2AE35u;
            return z ^ (z >> 16);
        }

        public float NextUnit()
        {
            var x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return (x >> 8) * 5.9604645e-8f; // / 2^24
        }
    }

    public interface IDirectRayResolver
    {
        void Resolve(DirectShot[] shots, int shotCount, CombatBody[] bodies, int bodyCount,
            BodyArmor[] armor, FlankMemory[] flanking, float now, float[] baseHeights, bool[] crested,
            ref DirectFire.DirectGrid grid, ref XorShift rng, DirectHit[] hits, float skyY);
    }

    public sealed class LegacyDirectRayResolver : IDirectRayResolver
    {
        public static readonly LegacyDirectRayResolver Instance = new LegacyDirectRayResolver();

        private LegacyDirectRayResolver() { }

        public void Resolve(DirectShot[] shots, int shotCount, CombatBody[] bodies, int bodyCount,
            BodyArmor[] armor, FlankMemory[] flanking, float now, float[] baseHeights, bool[] crested,
            ref DirectFire.DirectGrid grid, ref XorShift rng, DirectHit[] hits, float skyY)
        {
            DirectFire.Resolve(shots, shotCount, bodies, bodyCount, armor, flanking, now,
                baseHeights, crested, ref grid, ref rng, hits, skyY);
        }
    }

    public interface IShotOcclusion
    {
        float MaximumElevationM { get; }

        // Return the first terrain contact within the supplied interval, or +infinity.
        float FirstBlocker(DirectShot shot, float limit);
    }

    public sealed class OccludedDirectRayResolver : IDirectRayResolver
    {
        private readonly IShotOcclusion occlusion;

        public OccludedDirectRayResolver(IShotOcclusion occlusion)
        {
            if (occlusion == null) throw new ArgumentNullException("occlusion");
            this.occlusion = occlusion;
        }

        public void Resolve(DirectShot[] shots, int shotCount, CombatBody[] bodies, int bodyCount,
            BodyArmor[] armor, FlankMemory[] flanking, float now, float[] baseHeights, bool[] crested,
            ref DirectFire.DirectGrid grid, ref XorShift rng, DirectHit[] hits, float skyY)
        {
            DirectFire.Resolve(shots, shotCount, bodies, bodyCount, armor, flanking, now,
                baseHeights, crested, ref grid, ref rng, hits, Math.Max(skyY, occlusion.MaximumElevationM + DirectFire.SkyMarginM), occlusion);
        }
    }

    public static class DirectFire
    {
        // shots * bodies at or below this resolves brute force; above it the
        // grid wins. Calibrated by benchmark: grid build ~0.19ms vs brute
        // ~28us/shot at 3020 bodies, so crossover sits near 7 shots (~21000).
        public const long BruteThreshold = 20000;

        // High ground (AoE2 style): the higher unit deals +25% and takes
        // -25%. One comparison serves both directions: it feeds the shot's
        // elevationMultiplier, so the uphill shooter gets 1.25 and the
        // downhill reply gets 0.75. Threshold is a starting guess: tune it.
        // Reverse-slope exception: a unit holding a fresh crest (see
        // CrestMemory) keeps neither benefit while debuffed, so charging
        // over a hilltop never ambushes the reverse slope below for free.
        public const float HighGroundThresholdM = 2f;

        // Frontal arc is +-60 degrees off the facing: a hit counts as
        // frontal when dot(normalized victim->muzzle, facing) exceeds
        // cos(60). Compared against the cosine so hits cost no trig.
        public const float FrontalDot = 0.5f;

        public static float ElevationMultiplier(float shooterY, float targetY)
        {
            return ElevationMultiplier(shooterY, targetY, false, false);
        }

        // Crest flags strip only the debuffed unit's own high-ground
        // benefits: a crested shooter above its target deals 1.0 instead
        // of 1.25, and a crested target above its shooter is hit for 1.0
        // instead of 0.75. Downhill penalties are not benefits, so a
        // crested unit shooting uphill still eats the 0.75.
        public static float ElevationMultiplier(
            float shooterY, float targetY, bool shooterCrested, bool targetCrested)
        {
            var dh = shooterY - targetY;
            if (dh >= HighGroundThresholdM)
                return shooterCrested ? 1f : 1.25f;
            if (dh <= -HighGroundThresholdM)
                return targetCrested ? 1f : 0.75f;
            return 1f;
        }

        // Elevation factor for a resolved hit, from unit ground heights
        // (terrain elevation, unbiased: muzzle heights would tilt it by a
        // meter against a 2m threshold). baseHeights parallels bodies and
        // may be null (flat datum: always 1). The firer's ground comes
        // from bodies[excludeIndex] per the DirectShot contract; firer-less
        // shots (-1) fall back to muzzle height. crested parallels bodies
        // and may be null (see CrestMemory).
        static float ElevationFactor(DirectShot shot,
            float[] baseHeights, bool[] crested, int bestBody)
        {
            if (baseHeights == null)
                return 1f;
            var shooterGround = shot.excludeIndex >= 0
                ? baseHeights[shot.excludeIndex] : shot.oy;
            var shooterCrested = crested != null
                && shot.excludeIndex >= 0 && crested[shot.excludeIndex];
            var targetCrested = crested != null && crested[bestBody];
            return ElevationMultiplier(shooterGround, baseHeights[bestBody],
                shooterCrested, targetCrested);
        }

        public static void AimDirection(
            float ox, float oy, float oz, float ax, float ay, float az,
            out float dx, out float dy, out float dz)
        {
            var x = ax - ox;
            var y = ay - oy;
            var z = az - oz;
            var len = MathF.Sqrt(x * x + y * y + z * z);
            if (len <= 1e-6f)
            {
                dx = 0f;
                dy = 0f;
                dz = 1f;
                return;
            }
            dx = x / len;
            dy = y / len;
            dz = z / len;
        }

        static float RayBodyT(DirectShot shot, CombatBody body, float baseY)
        {
            var entry = 0f;
            var exit = float.PositiveInfinity;
            if (Slab(shot.ox - body.x, shot.dx, -body.halfWidth, body.halfWidth, ref entry, ref exit)
                && Slab(shot.oz - body.z, shot.dz, -body.halfLength, body.halfLength, ref entry, ref exit)
                && Slab(shot.oy, shot.dy, baseY, baseY + body.topY, ref entry, ref exit))
                return entry;
            return float.PositiveInfinity;
        }

        // Maps supply actual terrain. Flat range fixtures use the datum plane.
        public const float MaxRayDistanceM = 10000f;

        // Sky ceiling rides this far above the highest terrain. Rays
        // climbing past it terminate: nothing flies up there.
        public const float SkyMarginM = 500f;

        static float ShotLimit(DirectShot shot, float skyY, bool useDatum)
        {
            var limit = shot.maxDistance;
            if (limit > MaxRayDistanceM)
                limit = MaxRayDistanceM;
            if (useDatum && shot.dy < 0f && shot.oy > 0f)
            {
                var tGround = -shot.oy / shot.dy;
                if (tGround < limit)
                    limit = tGround;
            }
            else if (useDatum && shot.dy < 0f)
            {
                limit = 0f; // buried muzzle: immediate terrain miss
            }
            if (shot.dy > 0f)
            {
                // Sky ceiling: nothing above skyY can be hit, so stop there.
                var tSky = (skyY - shot.oy) / shot.dy;
                if (tSky < limit)
                    limit = tSky;
            }
            if (limit < 0f)
                limit = 0f;
            return limit;
        }

        private static void ClipTerrain(DirectShot shot, IShotOcclusion occlusion,
            float bodyDistance, ref int bestBody, ref float limit)
        {
            if (occlusion == null) return;
            float distance = occlusion.FirstBlocker(shot, Math.Min(bodyDistance, limit));
            if (distance <= bodyDistance && distance < limit)
            {
                bestBody = -1;
                limit = distance;
            }
        }

        internal static DirectHit FinishShot(DirectShot shot, float roll,
            CombatBody[] bodies, BodyArmor[] armor,
            FlankMemory[] flanking, float now,
            float[] baseHeights, bool[] crested,
            int bestBody, float bestT, float limit, ref XorShift rng)
        {
            DirectHit hit = new DirectHit();
            hit.damageRoll = roll;
            if (bestBody >= 0)
            {
                hit.bodyIndex = bestBody;
                hit.distance = bestT;
                var damage = shot.baseDamage * (0.5f + roll)
                    * shot.coverMultiplier
                    * ElevationFactor(shot, baseHeights, crested, bestBody);
                hit.penetrated = damage > 0f;
                if (armor != null)
                {
                    var a = armor[bestBody];
                    // Flat integer reduction, AoE-style: every unit
                    // subtracts direct armor. Tanks with frontal armor
                    // roll the percentage on top, front arc only.
                    damage -= a.directArmor;
                    if ((a.minReduction > 0f || a.maxReduction > 0f)
                        && IsFrontal(shot, bodies[bestBody], a.fx, a.fz))
                    {
                        var span = a.maxReduction - a.minReduction;
                        var reduction = a.minReduction;
                        if (span > 0f)
                            reduction += span * rng.NextUnit();
                        damage *= 1f - reduction;
                    }
                    hit.penetrated = damage > 0f;
                    if (damage < 1f)
                        damage = 1f;
                }
                if (flanking != null)
                {
                    var memory = flanking[bestBody];
                    if (memory != null)
                    {
                        var body = bodies[bestBody];
                        var bearing = MathF.Atan2(shot.ox - body.x, shot.oz - body.z);
                        damage *= memory.RecordAndBonus(now, bearing);
                    }
                }
                hit.damage = damage;
            }
            else
            {
                hit.bodyIndex = -1;
                hit.distance = limit;
                hit.damage = 0f;
            }
            return hit;
        }

        // True when the muzzle sits inside the victim's frontal arc. Muzzle
        // inside the victim (point blank, top-down) reads non-frontal.
        static bool IsFrontal(DirectShot shot, CombatBody body, float fx, float fz)
        {
            return IsFrontal(shot.ox - body.x, shot.oz - body.z, fx, fz);
        }

        public static bool IsFrontal(float sx, float sz, float fx, float fz)
        {
            var lenSq = sx * sx + sz * sz;
            if (lenSq < 1e-6f)
                return false;
            var inv = 1f / MathF.Sqrt(lenSq);
            return (sx * inv) * fx + (sz * inv) * fz > FrontalDot;
        }

        // O(shots * bodies). No setup cost, so it wins for small batches.
        // armor parallels bodies by index and may be null (no frontal armor).
        // flanking parallels bodies by index (null element = no memory, e.g.
        // infantry) and the whole array may be null; now is sim time.
        // baseHeights (unit ground heights) may be null (flat datum);
        // crested parallels bodies and may be null (see CrestMemory).
        public static void ResolveBrute(
            DirectShot[] shots, int shotCount,
            CombatBody[] bodies, int bodyCount, BodyArmor[] armor,
            FlankMemory[] flanking, float now,
            float[] baseHeights, bool[] crested,
            ref XorShift rng, DirectHit[] hits, float skyY = float.PositiveInfinity,
            IShotOcclusion occlusion = null)
        {
            for (var s = 0; s < shotCount; s++)
            {
                var shot = shots[s];
                var roll = rng.NextUnit();
                var limit = ShotLimit(shot, skyY, occlusion == null);
                var bestT = float.PositiveInfinity;
                var bestBody = -1;
                for (var b = 0; b < bodyCount; b++)
                {
                    if (b == shot.excludeIndex)
                        continue;
                    var body = bodies[b];
                    var groundY = baseHeights != null ? baseHeights[b] : 0f;
                    var t = RayBodyT(shot, body, groundY);
                    if (t < limit && (t < bestT || (t == bestT && b < bestBody)))
                    {
                        bestT = t;
                        bestBody = b;
                    }
                }
                ClipTerrain(shot, occlusion, bestT, ref bestBody, ref limit);
                hits[s] = FinishShot(shot, roll, bodies, armor, flanking, now,
                    baseHeights, crested,
                    bestBody, bestT, limit, ref rng);
            }
        }

        // Uniform XZ grid in CSR layout. Small bodies (diameter <= cellSize,
        // so each overlaps at most 4 cells) are filed in EVERY overlapped
        // cell; oversized or out-of-bounds bodies go in `overflow` and are
        // tested against every shot (buildings are few, so this stays cheap).
        // All arrays are caller-allocated once and reused: Build writes but
        // never allocates.
        public struct DirectGrid
        {
            public float minX;
            public float minZ;
            public float cellSize;
            public int nx;
            public int nz;
            public float maxSmallRadius; // set by Build, DDA exit margin
            public int[] cellStart; // length nx * nz + 1
            public int[] cellCursor; // length nx * nz
            public int[] cellEntries; // length >= 4 * bodyCount
            public int[] overflow; // length >= bodyCount
            public int overflowCount; // set by Build
        }

        public static void BuildGrid(CombatBody[] bodies, int bodyCount, ref DirectGrid grid)
        {
            var cells = grid.nx * grid.nz;
            for (var i = 0; i <= cells; i++)
                grid.cellStart[i] = 0;
            grid.overflowCount = 0;
            grid.maxSmallRadius = 0f;
            var maxX = grid.minX + grid.nx * grid.cellSize;
            var maxZ = grid.minZ + grid.nz * grid.cellSize;
            for (var b = 0; b < bodyCount; b++)
            {
                var body = bodies[b];
                if (UsesOverflow(body, ref grid, maxX, maxZ))
                {
                    grid.overflow[grid.overflowCount++] = b;
                    continue;
                }
                grid.maxSmallRadius = Math.Max(grid.maxSmallRadius, Math.Max(body.halfWidth, body.halfLength));
                int ix0, ix1, iz0, iz1;
                BodyCells(body, ref grid, out ix0, out ix1, out iz0, out iz1);
                for (var iz = iz0; iz <= iz1; iz++)
                {
                    for (var ix = ix0; ix <= ix1; ix++)
                        grid.cellStart[ix + iz * grid.nx + 1]++;
                }
            }
            for (var c = 0; c < cells; c++)
                grid.cellStart[c + 1] += grid.cellStart[c];
            Array.Copy(grid.cellStart, 0, grid.cellCursor, 0, cells);
            for (var b = 0; b < bodyCount; b++)
            {
                var body = bodies[b];
                if (UsesOverflow(body, ref grid, maxX, maxZ))
                    continue;
                int ix0, ix1, iz0, iz1;
                BodyCells(body, ref grid, out ix0, out ix1, out iz0, out iz1);
                for (var iz = iz0; iz <= iz1; iz++)
                {
                    for (var ix = ix0; ix <= ix1; ix++)
                        grid.cellEntries[grid.cellCursor[ix + iz * grid.nx]++] = b;
                }
            }
        }

        static bool UsesOverflow(CombatBody body, ref DirectGrid grid, float maxX, float maxZ)
        {
            return body.halfWidth * 2f > grid.cellSize || body.halfLength * 2f > grid.cellSize
                || body.x - body.halfWidth < grid.minX || body.x + body.halfWidth > maxX
                || body.z - body.halfLength < grid.minZ || body.z + body.halfLength > maxZ;
        }

        // Clamped XZ cell range overlapped by the box.
        static void BodyCells(
            CombatBody body, ref DirectGrid grid,
            out int ix0, out int ix1, out int iz0, out int iz1)
        {
            ix0 = (int)((body.x - body.halfWidth - grid.minX) / grid.cellSize);
            ix1 = (int)((body.x + body.halfWidth - grid.minX) / grid.cellSize);
            iz0 = (int)((body.z - body.halfLength - grid.minZ) / grid.cellSize);
            iz1 = (int)((body.z + body.halfLength - grid.minZ) / grid.cellSize);
            if (ix0 < 0)
                ix0 = 0;
            if (iz0 < 0)
                iz0 = 0;
            if (ix1 >= grid.nx)
                ix1 = grid.nx - 1;
            if (iz1 >= grid.nz)
                iz1 = grid.nz - 1;
        }

        // Grid-accelerated resolve: overflow bodies tested exactly, small
        // bodies visited along the ray (Amanatides & Woo DDA). Exactly
        // vertical rays fall back to brute force for that one shot.
        public static void ResolveGrid(
            DirectShot[] shots, int shotCount,
            CombatBody[] bodies, int bodyCount, BodyArmor[] armor,
            FlankMemory[] flanking, float now,
            float[] baseHeights, bool[] crested,
            ref DirectGrid grid, ref XorShift rng, DirectHit[] hits, float skyY = float.PositiveInfinity,
            IShotOcclusion occlusion = null)
        {
            for (var s = 0; s < shotCount; s++)
            {
                var shot = shots[s];
                var roll = rng.NextUnit();
                var limit = ShotLimit(shot, skyY, occlusion == null);
                var bestT = float.PositiveInfinity;
                var bestBody = -1;
                for (var o = 0; o < grid.overflowCount; o++)
                {
                    var b = grid.overflow[o];
                    if (b == shot.excludeIndex)
                        continue;
                    var body = bodies[b];
                    var groundY = baseHeights != null ? baseHeights[b] : 0f;
                    var t = RayBodyT(shot, body, groundY);
                    if (t < limit && (t < bestT || (t == bestT && b < bestBody)))
                    {
                        bestT = t;
                        bestBody = b;
                    }
                }
                if (shot.dx == 0f && shot.dz == 0f)
                {
                    // Vertical ray: test every body (rare path; re-testing
                    // overflow bodies yields the same t, so it stays exact).
                    for (var b = 0; b < bodyCount; b++)
                    {
                        if (b == shot.excludeIndex)
                            continue;
                        var body = bodies[b];
                        var groundY = baseHeights != null ? baseHeights[b] : 0f;
                        var t = RayBodyT(shot, body, groundY);
                        if (t < limit && (t < bestT || (t == bestT && b < bestBody)))
                        {
                            bestT = t;
                            bestBody = b;
                        }
                    }
                }
                else
                {
                    GridShot(shot, bodies, ref grid, baseHeights, limit, ref bestT, ref bestBody, skyY);
                }
                ClipTerrain(shot, occlusion, bestT, ref bestBody, ref limit);
                hits[s] = FinishShot(shot, roll, bodies, armor, flanking, now,
                    baseHeights, crested,
                    bestBody, bestT, limit, ref rng);
            }
        }

        static void GridShot(
            DirectShot shot, CombatBody[] bodies, ref DirectGrid grid,
            float[] baseHeights, float limit, ref float bestT, ref int bestBody, float skyY)
        {
            // Slab test: advance rays starting outside the grid to its entry.
            var maxX = grid.minX + grid.nx * grid.cellSize;
            var maxZ = grid.minZ + grid.nz * grid.cellSize;
            var tEnter = 0f;
            var tExit = float.PositiveInfinity;
            if (!Slab(shot.ox, shot.dx, grid.minX, maxX, ref tEnter, ref tExit))
                return;
            if (!Slab(shot.oz, shot.dz, grid.minZ, maxZ, ref tEnter, ref tExit))
                return;
            var tCeil = float.PositiveInfinity;
            if (shot.dy > 0f)
            {
                tCeil = (skyY - shot.oy) / shot.dy;
                if (tCeil < 0f)
                    return; // above the ceiling and climbing: pure sky
            }
            var px = shot.ox + shot.dx * tEnter;
            var pz = shot.oz + shot.dz * tEnter;
            var ix = (int)((px - grid.minX) / grid.cellSize);
            var iz = (int)((pz - grid.minZ) / grid.cellSize);
            if (ix < 0)
                ix = 0;
            else if (ix >= grid.nx)
                ix = grid.nx - 1;
            if (iz < 0)
                iz = 0;
            else if (iz >= grid.nz)
                iz = grid.nz - 1;
            int stepX = shot.dx > 0f ? 1 : -1;
            int stepZ = shot.dz > 0f ? 1 : -1;
            var tDeltaX = shot.dx != 0f ? grid.cellSize / MathF.Abs(shot.dx) : float.PositiveInfinity;
            var tDeltaZ = shot.dz != 0f ? grid.cellSize / MathF.Abs(shot.dz) : float.PositiveInfinity;
            var nextX = stepX > 0
                ? grid.minX + (ix + 1) * grid.cellSize
                : grid.minX + ix * grid.cellSize;
            var nextZ = stepZ > 0
                ? grid.minZ + (iz + 1) * grid.cellSize
                : grid.minZ + iz * grid.cellSize;
            var tMaxX = shot.dx != 0f ? (nextX - px) / shot.dx + tEnter : float.PositiveInfinity;
            var tMaxZ = shot.dz != 0f ? (nextZ - pz) / shot.dz + tEnter : float.PositiveInfinity;
            var margin = grid.maxSmallRadius;
            var guard = grid.nx + grid.nz + 2;
            for (var iter = 0; iter < guard; iter++)
            {
                var c = ix + iz * grid.nx;
                for (var e = grid.cellStart[c]; e < grid.cellStart[c + 1]; e++)
                {
                    var b = grid.cellEntries[e];
                    if (b == shot.excludeIndex)
                        continue;
                    var body = bodies[b];
                    var groundY = baseHeights != null ? baseHeights[b] : 0f;
                    var t = RayBodyT(shot, body, groundY);
                    if (t < limit && (t < bestT || (t == bestT && b < bestBody)))
                    {
                        bestT = t;
                        bestBody = b;
                    }
                }
                // A small body in a later cell can still win if its box
                // reaches back across the boundary, hence the margin.
                var nearestExit = tMaxX < tMaxZ ? tMaxX : tMaxZ;
                if (nearestExit > bestT + margin || nearestExit > tCeil)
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

        static bool Slab(float o, float d, float lo, float hi, ref float tEnter, ref float tExit)
        {
            if (d > -1e-12f && d < 1e-12f)
                return o >= lo && o <= hi;
            var t0 = (lo - o) / d;
            var t1 = (hi - o) / d;
            if (t0 > t1)
            {
                var tmp = t0;
                t0 = t1;
                t1 = tmp;
            }
            if (t0 > tEnter)
                tEnter = t0;
            if (t1 < tExit)
                tExit = t1;
            return tEnter <= tExit && tExit >= 0f;
        }

        // Single entry point: picks brute force or grid by estimated cost.
        // armor parallels bodies by index and may be null (no frontal armor).
        // flanking parallels bodies by index (null element = no memory, e.g.
        // infantry) and the whole array may be null; now is sim time.
        // baseHeights (unit ground heights) may be null (flat datum);
        // crested parallels bodies and may be null (see CrestMemory).
        public static void Resolve(
            DirectShot[] shots, int shotCount,
            CombatBody[] bodies, int bodyCount, BodyArmor[] armor,
            FlankMemory[] flanking, float now,
            float[] baseHeights, bool[] crested,
            ref DirectGrid grid, ref XorShift rng, DirectHit[] hits, float skyY = float.PositiveInfinity,
            IShotOcclusion occlusion = null)
        {
            if ((long)shotCount * bodyCount <= BruteThreshold)
            {
                ResolveBrute(shots, shotCount, bodies, bodyCount, armor, flanking, now,
                    baseHeights, crested, ref rng, hits, skyY, occlusion);
            }
            else
            {
                BuildGrid(bodies, bodyCount, ref grid);
                ResolveGrid(shots, shotCount, bodies, bodyCount, armor, flanking, now,
                    baseHeights, crested, ref grid, ref rng, hits, skyY, occlusion);
            }
        }
    }
}

