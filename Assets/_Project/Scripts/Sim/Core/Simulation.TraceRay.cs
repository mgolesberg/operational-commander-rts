using System;
using System.Collections.Generic;

namespace Sim.Core
{
    public enum RayTerminationKind { MapBoundary, Terrain, Unit, Building }

    public readonly struct RayObject : IEquatable<RayObject>
    {
        public readonly RayTerminationKind Kind;
        public readonly uint Id;

        public RayObject(RayTerminationKind kind, uint id)
        {
            Kind = kind;
            Id = id;
        }

        public bool Equals(RayObject other) => Kind == other.Kind && Id == other.Id;
    }

    public readonly struct RayTermination
    {
        public readonly PointCm Point;
        public readonly RayObject Object;

        internal RayTermination(PointCm point, RayObject hit)
        {
            Point = point;
            Object = hit;
        }
    }

    public sealed partial class Simulation
    {
        // All factors are coordinate differences in doubled centimeters. Decimal
        // cross products are exact throughout that range, including int32 extremes.
        internal readonly struct RayTime : IComparable<RayTime>
        {
            internal readonly long N, D;
            internal RayTime(long n, long d)
            {
                N = d < 0 ? -n : n;
                D = Math.Abs(d);
            }

            public int CompareTo(RayTime other) =>
                ((decimal)N * other.D).CompareTo((decimal)other.N * D);
        }

        private struct WorldRay
        {
            internal PointCm Start;
            internal long X, Y, Z;
            internal RayTime Limit;
            internal RayObject Hit;

            internal void Test(RayObject candidate, RayObject exclude, long left, long right,
                long bottom, long top, long floor, long ceiling)
            {
                if (candidate.Equals(exclude)) return;
                var entry = new RayTime(0, 1);
                var exit = Limit;
                if (!Slab(2L * Start.X, 2 * X, left, right, ref entry, ref exit) ||
                    !Slab(2L * Start.Y, 2 * Y, bottom, top, ref entry, ref exit) ||
                    !Slab(2L * Start.Z, 2 * Z, floor, ceiling, ref entry, ref exit))
                    return;
                int order = entry.CompareTo(Limit);
                if (order < 0 || (order == 0 && Hit.Kind != RayTerminationKind.MapBoundary &&
                    ((int)candidate.Kind < (int)Hit.Kind || (candidate.Kind == Hit.Kind && candidate.Id < Hit.Id))))
                {
                    Limit = entry;
                    Hit = candidate;
                }
            }
        }

        private TerrainRayQuery worldRayTerrain;
        private SpatialIndex buildingRayIndex;
        private Dictionary<uint, Occluder> buildingRayBoxes;

        // The future building system can publish and remove its derived boxes here.
        internal void SetBuildingRayBox(Occluder box)
        {
            if (box.Id == 0) throw new ArgumentException("A building box requires a stable ID.", nameof(box));
            buildingRayIndex ??= new SpatialIndex();
            buildingRayBoxes ??= new Dictionary<uint, Occluder>();
            buildingRayIndex.Upsert(box.Id, new BoundsCm(box.Min.X, box.Min.Y, box.Max.X, box.Max.Y));
            buildingRayBoxes[box.Id] = box;
        }

        internal void RemoveBuildingRayBox(uint id)
        {
            buildingRayIndex?.Remove(id);
            buildingRayBoxes?.Remove(id);
            buildingHealth.Remove(id);
        }
        private SpatialIndex gameplayRayIndex;
        private ulong gameplayRayTick;
        private int gameplayRayCount = -1;
        private readonly List<uint> rayCellBodies = new List<uint>();
        private readonly HashSet<uint> raySeenBodies = new HashSet<uint>();

        /// <summary>Returns the first termination along the ray through target, in simulation centimeters.</summary>
        public RayTermination TraceRay(PointCm start, PointCm target, RayObject exclude = default) =>
            TraceRay(start, target, exclude, scanAllUnits: false);

        internal int RayUnitCandidates { get; private set; }

        internal RayTermination TraceRay(PointCm start, PointCm target, RayObject exclude, bool scanAllUnits,
            bool segment = false)
        {
            RayUnitCandidates = 0;
            var ray = new WorldRay
            {
                Start = start,
                X = (long)target.X - start.X,
                Y = (long)target.Y - start.Y,
                Z = (long)target.Z - start.Z
            };
            if (ray.X == 0 && ray.Y == 0 && ray.Z == 0)
                throw new ArgumentException("A ray needs a direction.", nameof(target));

            // Absolute 4000 m elevation cap (D-017 revisit): rays starting below
            // it trace normally, so high aircraft participate in queries.
            int sky = 400000;
            if (start.X < 0 || start.X > WidthCm || start.Y < 0 || start.Y > HeightCm || start.Z > sky)
                return new RayTermination(start, default);

            ray.Limit = new RayTime(segment ? 1 : long.MaxValue, 1);
            ClipExit(start.X, ray.X, 0, WidthCm, ref ray.Limit);
            ClipExit(start.Y, ray.Y, 0, HeightCm, ref ray.Limit);
            ClipExit(start.Z, ray.Z, int.MinValue, sky, ref ray.Limit);
            TraceRayObjects(ref ray, exclude, scanAllUnits);
            if (buildingRayBoxes?.Count > 0 && ray.Limit.N > 0)
            {
                raySeenBodies.Clear();
                WalkRayGrid(buildingRayIndex, false, 1000, false, ref ray, exclude, buildings: true);
                if (buildingRayIndex.HasRegionalOnly)
                    WalkRayGrid(buildingRayIndex, true, Heightfield.TileCm, false, ref ray, exclude, buildings: true);
            }

            if (terrain != null && ray.Limit.N > 0)
            {
                worldRayTerrain ??= new TerrainRayQuery(this);
                if (worldRayTerrain.TryFirstContact(start, target, SurfaceFlags.BlocksRays,
                    ray.Limit.N, ray.Limit.D, out TerrainContact ground) &&
                    ground.Numerator * ray.Limit.D < ray.Limit.N * ground.Denominator)
                {
                    int Coordinate(int origin, long delta)
                    {
                        var value = origin * ground.Denominator + delta * ground.Numerator;
                        var offset = (System.Numerics.BigInteger.Abs(value) * 2 + ground.Denominator)
                            / (2 * ground.Denominator);
                        return (int)(value.Sign < 0 ? -offset : offset);
                    }

                    return new RayTermination(new PointCm(Coordinate(start.X, ray.X),
                        Coordinate(start.Y, ray.Y), Coordinate(start.Z, ray.Z)),
                        new RayObject(RayTerminationKind.Terrain, ground.SurfaceId));
                }
            }

            return new RayTermination(new PointCm(RayCoordinate(start.X, ray.X, ray.Limit),
                RayCoordinate(start.Y, ray.Y, ray.Limit), RayCoordinate(start.Z, ray.Z, ray.Limit)), ray.Hit);
        }

        private static int RayCoordinate(int origin, long delta, RayTime time) =>
            (int)Math.Round(origin + (decimal)delta * time.N / time.D, MidpointRounding.AwayFromZero);

        private static void ClipExit(int start, long delta, int min, int max, ref RayTime limit)
        {
            if (delta == 0) return;
            var time = new RayTime((long)(delta > 0 ? max : min) - start, delta);
            if (time.CompareTo(limit) < 0) limit = time;
        }

        internal static bool Slab(long start, long delta, long min, long max,
            ref RayTime entry, ref RayTime exit)
        {
            if (delta == 0) return start >= min && start <= max;
            var near = new RayTime((delta > 0 ? min : max) - start, delta);
            var far = new RayTime((delta > 0 ? max : min) - start, delta);
            if (near.CompareTo(entry) > 0) entry = near;
            if (far.CompareTo(exit) < 0) exit = far;
            return entry.CompareTo(exit) <= 0;
        }

        private void TraceRayObjects(ref WorldRay ray, RayObject exclude, bool scanAllUnits)
        {
            bool gameplay = gameplayOrders != null;
            int count = gameplay ? gameplayTracker.Count : Count;
            if (count == 0 || ray.Limit.N == 0) return;
            long steps = 3 + ((long)Math.Abs((decimal)ray.X * ray.Limit.N / ray.Limit.D) +
                (long)Math.Abs((decimal)ray.Y * ray.Limit.N / ray.Limit.D)) / 1000;
            if (scanAllUnits || count <= steps)
            {
                for (int i = 0; i < count; i++)
                    TestRayUnit(gameplay ? (uint)gameplayTracker.Slot(i).id : ids[active[i]], gameplay, ref ray, exclude);
                return;
            }

            SpatialIndex index;
            if (gameplay)
            {
                if (gameplayRayIndex == null || gameplayRayTick != Tick || gameplayRayCount != count)
                {
                    gameplayRayIndex ??= new SpatialIndex();
                    for (int i = 0; i < count; i++)
                    {
                        var unit = gameplayTracker.Slot(i);
                        uint key = (uint)unit.id + 1;
                        if (!ReadGameplayRayBox(unit.id, out PointCm center, out int width, out int length, out _))
                        {
                            gameplayRayIndex.Remove(key);
                            continue;
                        }
                        gameplayRayIndex.Upsert(key, new BoundsCm(center.X - (width + 1) / 2,
                            center.Y - (length + 1) / 2, center.X + (width + 1) / 2, center.Y + (length + 1) / 2));
                    }
                    gameplayRayTick = Tick;
                    gameplayRayCount = count;
                }
                index = gameplayRayIndex;
            }
            else
            {
                EnsureUnitIndex();
                index = unitIndex;
            }

            raySeenBodies.Clear();
            WalkRayGrid(index, false, 1000, gameplay, ref ray, exclude);
            if (index.HasRegionalOnly)
                WalkRayGrid(index, true, Heightfield.TileCm, gameplay, ref ray, exclude);
        }

        private void WalkRayGrid(SpatialIndex index, bool regional, int size, bool gameplay,
            ref WorldRay ray, RayObject exclude, bool buildings = false)
        {
            int x = ray.Start.X / size;
            int y = ray.Start.Y / size;
            int dx = Math.Sign(ray.X);
            int dy = Math.Sign(ray.Y);

            // Box bounds are indexed inclusively. At a crossing, the cell on
            // the positive side owns touching boxes, even when neither axis enters it.
            while (true)
            {
                TestRayCell(index, regional, x, y, gameplay, ref ray, exclude, buildings);
                var tx = dx == 0 ? new RayTime(long.MaxValue, 1) :
                    new RayTime(((long)x + (dx > 0 ? 1 : 0)) * size - ray.Start.X, ray.X);
                var ty = dy == 0 ? new RayTime(long.MaxValue, 1) :
                    new RayTime(((long)y + (dy > 0 ? 1 : 0)) * size - ray.Start.Y, ray.Y);
                int order = tx.CompareTo(ty);
                var next = order <= 0 ? tx : ty;
                if (next.CompareTo(ray.Limit) > 0) return;
                if (order == 0)
                    TestRayCell(index, regional, x + Math.Max(0, dx), y + Math.Max(0, dy),
                        gameplay, ref ray, exclude, buildings);
                if (order <= 0) x += dx;
                if (order >= 0) y += dy;
            }
        }

        private void TestRayCell(SpatialIndex index, bool regional, int x, int y, bool gameplay,
            ref WorldRay ray, RayObject exclude, bool buildings)
        {
            index.CollectRayCell(regional, x, y, rayCellBodies);
            foreach (uint key in rayCellBodies)
            {
                if ((regional && !index.IsRegionalOnly(key)) || !raySeenBodies.Add(key)) continue;
                if (buildings)
                {
                    Occluder box = buildingRayBoxes[key];
                    if ((box.Flags & SurfaceFlags.BlocksRays) == 0) continue;
                    ray.Test(new RayObject(RayTerminationKind.Building, key), exclude,
                        2L * box.Min.X, 2L * box.Max.X, 2L * box.Min.Y, 2L * box.Max.Y,
                        2L * box.Min.Z, 2L * box.Max.Z);
                }
                else TestRayUnit(gameplay ? key - 1 : key, gameplay, ref ray, exclude);
            }
        }

        private void TestRayUnit(uint id, bool gameplay, ref WorldRay ray, RayObject exclude)
        {
            RayUnitCandidates++;
            PointCm center;
            int width, length, height;
            if (gameplay)
            {
                if (!ReadGameplayRayBox((int)id, out center, out width, out length, out height)) return;
            }
            else
            {
                if (!slots.TryGetValue(id, out int slot) || health[slot] == 0) return;
                var definition = types[type[slot]];
                center = new PointCm(x[slot], y[slot], z[slot]);
                width = definition.WidthCm;
                length = definition.LengthCm;
                height = definition.HeightCm;
            }

            ray.Test(new RayObject(RayTerminationKind.Unit, id), exclude,
                2L * center.X - width, 2L * center.X + width,
                2L * center.Y - length, 2L * center.Y + length,
                2L * center.Z, 2L * (center.Z + (long)height));
        }

        private bool ReadGameplayRayBox(int id, out PointCm center, out int width, out int length, out int height)
        {
            center = default;
            width = length = height = 0;
            if (!gameplayOrders.IsAlive(id) || gameplayOrders.IsInside(id) ||
                gameplayTracker.SlotOf(id) < 0) return false;
            bool exterior = gameplayOrders.IsExteriorRider(id);
            center = gameplayTracker.Center(id);
            width = exterior ? 100 : (int)((gameplayOrders.hitboxHalfWidthMm[id] * 2 + 5) / 10);
            length = exterior ? 100 : (int)((gameplayOrders.hitboxHalfLengthMm[id] * 2 + 5) / 10);
            height = (int)((gameplayOrders.EffTopUm(id) + 5000L) / 10000L);
            return true;
        }

        private static int Centimeters(float meters) =>
            (int)Math.Round((double)meters * 100, MidpointRounding.AwayFromZero);
    }
}
