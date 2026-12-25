using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    internal sealed class ExplosionIntervals
    {
        private readonly List<(long Start, long End)> spans = new List<(long, long)>();
        internal void Clear() => spans.Clear();
        internal void Add(long start, long end)
        {
            if (start >= end) return;
            int i = 0;
            while (i < spans.Count && spans[i].End < start) i++;
            while (i < spans.Count && spans[i].Start <= end)
            {
                start = Math.Min(start, spans[i].Start);
                end = Math.Max(end, spans[i].End);
                spans.RemoveAt(i);
            }
            spans.Insert(i, (start, end));
        }

        internal int Depth(int length)
        {
            long sum = 0;
            foreach (var span in spans) sum += span.End - span.Start;
            return sum == 0 || length == 0 ? 0 : Math.Max(1, (int)((sum * length + (1L << 29)) >> 30));
        }
    }

    public sealed partial class Simulation
    {
        private readonly Dictionary<uint, (int HP, int Direct, int Blast, int Side)> buildingHealth =
            new Dictionary<uint, (int, int, int, int)>();

        // A neutral building provides cover. Assign a side to allow automatic acquisition.
        public void RegisterGameplayBuilding(Occluder box, int healthMhp, int directArmorMhp, int blastArmorMhp, int side = -1)
        {
            if (gameplayOrders == null || Tick != 0 || healthMhp <= 0 || directArmorMhp < 0 || blastArmorMhp < 0 ||
                box.Min.X >= box.Max.X || box.Min.Y >= box.Max.Y || box.Min.Z >= box.Max.Z ||
                side < -1 || buildingHealth.ContainsKey(box.Id)) throw new ArgumentException("Invalid gameplay building.");
            SetBuildingRayBox(box);
            buildingHealth.Add(box.Id, (healthMhp, directArmorMhp, blastArmorMhp, side));
        }

        public int BuildingHealthMhp(uint id) => buildingHealth.TryGetValue(id, out var state) ? state.HP : 0;

        internal sealed class ExplosionScene
        {
            private const long One = SimFixed.OneQ30;
            private readonly Simulation world;
            private readonly GameplayUnits units;
            private readonly TerrainRayQuery terrain;
            private readonly IExplosionTerrain fallback;
            private readonly List<uint> ids = new List<uint>();
            private readonly List<Box> boxes = new List<Box>();
            private readonly List<int> blockers = new List<int>();
            private readonly List<(int Index, int Damage)> changes = new List<(int, int)>();
            private readonly ExplosionIntervals intervals = new ExplosionIntervals();
            private int padding;
            internal int Rays, Tests, Rejected;
            internal bool Exhaustive, Reverse;

            internal ExplosionScene(Simulation world, ITerrainQueries map)
            {
                this.world = world;
                units = world.gameplayOrders;
                if (map is SimTerrainQueries) terrain = new TerrainRayQuery(world);
                else fallback = (IExplosionTerrain)map;
            }

            private static int Cm(long mm) => Math.Max(1, (int)((mm + 5) / 10));
            private static int Scale(long q) => (int)((q + Math.Sign(q) * (One / 2)) / One);
            private static int Length(long x, long y, long z) => (int)SimBallistics.ISqrt((ulong)(x*x + y*y + z*z));

            private struct Box
            {
                internal PointCm Center;
                internal int W, L, H, Radius, Direct, Blast;
                internal uint Id;
                internal bool Building, Blocks, Target, Rider, Armor;
                internal long Sin, Cos;

                internal PointCm Local(PointCm p)
                {
                    long x = p.X - Center.X, y = p.Y - Center.Y;
                    return new PointCm(Scale(x * Cos - y * Sin), Scale(x * Sin + y * Cos), p.Z - Center.Z);
                }

                internal PointCm Global(PointCm p) => new PointCm(Center.X + Scale(p.X * Cos + p.Y * Sin),
                    Center.Y + Scale(p.Y * Cos - p.X * Sin), Center.Z + p.Z);

                private static bool Slab(long start, long end, int size, ref long lo, ref long hi)
                {
                    long delta = (end - start) * 2;
                    if (delta == 0) return Math.Abs(start * 2) < size;
                    long a = (-size - start * 2) * One / delta, b = (size - start * 2) * One / delta;
                    lo = Math.Max(lo, Math.Min(a, b));
                    hi = Math.Min(hi, Math.Max(a, b));
                    return lo < hi;
                }

                internal void Intersect(PointCm start, PointCm end, ExplosionIntervals output)
                {
                    var a = Local(start);
                    var b = Local(end);
                    long lo = 0, hi = One;
                    if (Slab(a.X, b.X, W, ref lo, ref hi) && Slab(a.Y, b.Y, L, ref lo, ref hi) &&
                        Slab(a.Z, b.Z, H, ref lo, ref hi)) output.Add(lo, hi);
                }
            }

            private void Gather(PointCm source, int reach)
            {
                boxes.Clear();
                // The gameplay index uses movement radii. Include protruding rotated hulls.
                if (padding == 0)
                {
                    padding = 100; // Exterior riders occupy one meter.
                    for (int i = 0; i < world.Count; i++)
                    {
                        int id = world.active[i];
                        padding = Math.Max(padding, Cm(units.hitboxHalfWidthMm[id] + units.hitboxHalfLengthMm[id]) + 2);
                    }
                }
                // Include potential blockers along paths to the far edge of an eligible hull.
                int range = reach + 3 * padding;
                int left = source.X - range, bottom = source.Y - range;
                int right = source.X + range, top = source.Y + range;
                if (world.buildingHealth.Count > 0)
                {
                    world.buildingRayIndex.Query(new BoundsCm(source.X - reach, source.Y - reach,
                        source.X + reach, source.Y + reach), ids);
                    foreach (uint key in ids)
                    {
                        if (!world.buildingHealth.ContainsKey(key)) continue;
                        var box = world.buildingRayBoxes[key];
                        left = Math.Min(left, box.Min.X - padding);
                        bottom = Math.Min(bottom, box.Min.Y - padding);
                        right = Math.Max(right, box.Max.X + padding);
                        top = Math.Max(top, box.Max.Y + padding);
                    }
                }
                var bounds = new BoundsCm(left, bottom, right, top);
                world.QueryUnits(bounds, ids, out _);
                foreach (uint key in ids)
                {
                    int id = (int)key;
                    if (!world.ReadGameplayRayBox(id, out var feet, out int w, out int l, out int h)) continue;
                    w = Math.Max(1, w);
                    l = Math.Max(1, l);
                    h = Math.Max(1, h);
                    long yaw = world.yaw[id] * 360000000L / 65536L;
                    SimDirectAim.SinCosFull(SimDirectFire.WrapUdeg(yaw), out long sin, out long cos);
                    boxes.Add(new Box { Id = key, W = w, L = l, H = h, Radius = (w + l + 1) / 2,
                        Center = new PointCm(feet.X, feet.Y, feet.Z + h / 2), Sin = sin, Cos = cos,
                        Direct = units.armorDirect[id], Blast = units.armorBlast[id], Armor = units.hasArmor[id],
                        Target = true, Blocks = true, Rider = units.IsExteriorRider(id) });
                }
                if (world.buildingRayIndex == null) return;
                world.buildingRayIndex.Query(bounds, ids);
                foreach (uint key in ids)
                {
                    var box = world.buildingRayBoxes[key];
                    int w = box.Max.X - box.Min.X, l = box.Max.Y - box.Min.Y, h = box.Max.Z - box.Min.Z;
                    bool target = world.buildingHealth.TryGetValue(key, out var state);
                    boxes.Add(new Box { Id = key, Building = true, W = w, L = l, H = h, Radius = (w + l + 1) / 2,
                        Center = new PointCm(box.Min.X + w / 2, box.Min.Y + l / 2, box.Min.Z + h / 2), Cos = One,
                        Direct = state.Direct, Blast = state.Blast, Target = target, Blocks = (box.Flags & SurfaceFlags.BlocksRays) != 0 });
                }
            }

            internal void Resolve(PointCm source, in ExplosionEquations eq, ulong round, float time, bool dud)
            {
                Rays = Tests = Rejected = 0;
                if (dud)
                {
                    // A dudded munition is deleted without effect: no rays,
                    // no damage. The caller records the dud event.
                    world.gameplayOrders?.ResolveAirWarheads();
                    world.gameplayOrders?.ResolveCookoffs();
                    return;
                }
                Gather(source, eq.SearchCm);
                changes.Clear();
                uint seed = SimXorShift.MixSeed((uint)(world.Seed ^ round));
                for (int i = 0; i < boxes.Count; i++)
                {
                    int index = Reverse ? boxes.Count - i - 1 : i;
                    var box = boxes[index];
                    if (!box.Target) continue;
                    uint targetSeed = SimXorShift.MixSeed(seed ^ box.Id ^ (box.Building ? 0x80000000u : 0u));
                    int damage = Evaluate(index, source, eq, targetSeed);
                    if (damage > 0) changes.Add((index, damage));
                }
                // Preserve canonical death and dismount ordering even in the reversed test traversal.
                if (Reverse) changes.Reverse();
                foreach (var change in changes)
                {
                    var box = boxes[change.Index];
                    if (!box.Building) world.ApplyGameplayBlastDamage((int)box.Id, change.Damage, time);
                    else
                    {
                        var state = world.buildingHealth[box.Id];
                        state.HP -= change.Damage;
                        if (state.HP > 0) world.buildingHealth[box.Id] = state;
                        else world.RemoveBuildingRayBox(box.Id);
                    }
                }
                world.gameplayOrders?.ResolveAirWarheads();
                world.gameplayOrders?.ResolveCookoffs();
            }

            private int Evaluate(int index, PointCm source, in ExplosionEquations eq, uint seed)
            {
                var box = boxes[index];
                PointCm p = box.Local(source);
                int cm = ExplosionEquations.ClosestDistanceCm(p.X, p.Y, p.Z, box.W, box.L, box.H);
                if (cm > eq.SearchCm) { Rejected++; return 0; }
                long x = p.X, y = p.Y, z = p.Z;
                long norm = Math.Max(1L, (long)SimBallistics.ISqrt((ulong)(x*x + y*y + z*z) << 12));
                long area = ExplosionEquations.ProjectedAreaCm2(box.W, box.L, box.H,
                    x * 64 * One / norm, y * 64 * One / norm, z * 64 * One / norm);
                if (!Exhaustive && !eq.NeedsExposure(cm, area, seed)) { Rejected++; return 0; }
                Span<int> depths = stackalloc int[9];
                depths.Clear();
                bool front = box.Armor && SimDirectFire.SimIsFrontal((source.X - box.Center.X) * 10000L,
                    (source.Y - box.Center.Y) * 10000L, box.Sin, box.Cos);
                int mask = 0;
                if (!box.Rider)
                {
                    GatherBlockers(index, source, box);
                    bool ground = terrain == null || Math.Min(source.Z, box.Center.Z - (box.H + 1) / 2) < world.MaximumTerrainElevationCm;
                    if (Exhaustive || front || blockers.Count != 0 || ground)
                    {
                        Span<PointCm> points = stackalloc PointCm[9];
                        mask = ExplosionSilhouette.Sample(p, box.W, box.L, box.H, points);
                        for (int i = 0; i < 9; i++)
                            depths[i] = Trace(source, box.Global(points[i]), ground);
                    }
                }
                return eq.ResolveMhp(cm, area, depths, mask, front, z > (box.H + 1) / 2, box.Direct, box.Blast, seed);
            }

            private void GatherBlockers(int index, PointCm source, Box target)
            {
                blockers.Clear();
                int r = target.Radius + 2;
                long dx = target.Center.X - source.X, dy = target.Center.Y - source.Y;
                long span = Math.Abs(dx) + Math.Abs(dy);
                int left = Math.Min(source.X, target.Center.X - r), right = Math.Max(source.X, target.Center.X + r);
                int bottom = Math.Min(source.Y, target.Center.Y - r), top = Math.Max(source.Y, target.Center.Y + r);
                for (int j = 0; j < boxes.Count; j++)
                {
                    var b = boxes[j];
                    if (j == index || !b.Blocks) continue;
                    if (!Exhaustive)
                    {
                        int br = b.Radius + 2;
                        int bx = b.Building ? (b.W + 1) / 2 : br;
                        int by = b.Building ? (b.L + 1) / 2 : br;
                        if (b.Center.X + bx < left || b.Center.X - bx > right ||
                            b.Center.Y + by < bottom || b.Center.Y - by > top) continue;
                        // A ray to any sample stays inside this conservative strip.
                        long cross = dx * (b.Center.Y - source.Y) - dy * (b.Center.X - source.X);
                        if (Math.Abs(cross) > span * (br + r)) continue;
                    }
                    blockers.Add(j);
                }
            }

            private int Trace(PointCm start, PointCm end, bool ground)
            {
                Rays++;
                intervals.Clear();
                int length = Length(end.X - start.X, end.Y - start.Y, end.Z - start.Z);
                if (length == 0) return 0;
                if (ground && terrain != null) terrain.CollectOccupied(start, end, intervals);
                foreach (int index in blockers)
                {
                    Tests++;
                    boxes[index].Intersect(start, end, intervals);
                }
                int depth = intervals.Depth(length);
                if (fallback == null) return depth;
                // Older test maps expose only aggregate terrain depth.
                return Math.Max(depth, (int)Math.Ceiling(100 * fallback.TerrainObstruction(
                    start.X / 100f, start.Z / 100f, start.Y / 100f, end.X / 100f, end.Z / 100f, end.Y / 100f, length / 100f)));
            }
        }
    }
}
