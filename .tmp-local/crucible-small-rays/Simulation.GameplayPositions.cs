using System;
using System.Collections.Generic;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        // Gameplay and protocol are distinct world modes. Both use the
        // Simulation slot arrays, centimeter coordinates, and SpatialIndex.
        internal sealed class GameplayPositionRegistry : IUnitPositionRegistry
        {
            private readonly Simulation world;
            private readonly int lastX, lastY;
            private readonly float[] heading;
            private readonly float[] radius;
            private readonly int[] radiusCm;
            private readonly bool[] dirty;
            private readonly int[] dirtyIds;
            private int dirtyCount;
            private readonly SpatialIndex index = new SpatialIndex();
            internal readonly SpatialIndex BenchBlockers = global::RayBench.Mode == 0 ? null : new SpatialIndex();
            private readonly List<uint> candidates = new List<uint>();

            internal GameplayPositionRegistry(Simulation world, int widthM, int heightM)
            {
                this.world = world;
                lastX = checked(widthM * 100 - 1);
                lastY = checked(heightM * 100 - 1);
                heading = new float[world.Capacity];
                radius = new float[world.Capacity];
                radiusCm = new int[world.Capacity];
                dirty = new bool[world.Capacity];
                dirtyIds = new int[world.Capacity];
            }

            public int Count => world.Count;

            internal int Add(float x, float y, float yaw, float unitRadius)
            {
                if (world.freeCount == 0) return -1;
                int id = world.free[--world.freeCount];
                world.slots.Add((uint)id, id);
                world.ids[id] = (uint)id;
                world.denseIndex[id] = world.Count;
                world.active[world.Count++] = id;
                Stop(id);
                world.rx[id] = world.ry[id] = 0;
                radius[id] = unitRadius;
                radiusCm[id] = Math.Max(0, (int)Math.Ceiling(unitRadius * 100d));
                Move(id, x, y, yaw);
                MarkDirty(id);
                return id;
            }

            public int SlotOf(int id) => world.slots.ContainsKey((uint)id) ? world.denseIndex[id] : -1;

            public TrackedUnit Slot(int slot) => Read(world.active[slot]);

            public bool TryGet(int id, out TrackedUnit unit)
            {
                if (SlotOf(id) >= 0)
                {
                    unit = Read(id);
                    return true;
                }
                unit = default;
                return false;
            }

            private TrackedUnit Read(int id) => new TrackedUnit
            {
                id = id,
                x = world.x[id] / 100f,
                z = world.y[id] / 100f,
                yaw = heading[id],
                radius = radius[id]
            };

            private void Move(int id, float x, float y, float yaw)
            {
                int nextX = Math.Clamp(Centimeters(x), 0, lastX);
                int nextY = Math.Clamp(Centimeters(y), 0, lastY);
                SetPosition(id, nextX, nextY);
                SetHeading(id, yaw);
            }

            private void SetPosition(int id, int nextX, int nextY)
            {
                if (nextX != world.x[id] || nextY != world.y[id]) MarkDirty(id);
                world.x[id] = nextX;
                world.y[id] = nextY;
            }

            internal void SetHeading(int id, float yaw)
            {
                heading[id] = yaw;
                world.yaw[id] = unchecked((ushort)(int)Math.Round(yaw * (65536d / (2d * Math.PI))));
            }

            public void Stop(int id) => world.vx[id] = world.vy[id] = 0;

            public void CommitPose(TrackedUnit unit) => SetHeading(unit.id, unit.yaw);

            public void Place(int id, float x, float y, float yaw)
            {
                Stop(id);
                world.rx[id] = world.ry[id] = 0;
                Move(id, x, y, yaw);
            }

            internal float BaseY(int id) => world.z[id] / 100f;

            internal float VelXMS(int id) => world.vx[id] / 1000f;
            internal float VelZMS(int id) => world.vy[id] / 1000f;

            internal float Heading(int id) => heading[id];

            internal long HeadingUdeg(int id) => world.yaw[id] * 360000000L / 65536L;

            internal void RestoreCollider(int id, float restoredHeading, float restoredRadius)
            {
                heading[id] = restoredHeading;
                radius[id] = restoredRadius;
                radiusCm[id] = Math.Max(0, (int)Math.Ceiling(restoredRadius * 100d));
                MarkDirty(id);
            }

            internal void SetBaseY(int id, float height) => world.z[id] = Centimeters(height);

            internal PointCm Center(int id) => new PointCm(world.x[id], world.y[id], world.z[id]);

            public bool TryAdvance(ref TrackedUnit unit, double vx, double vy, float dt, ITerrainQueries terrain)
            {
                int id = unit.id;
                world.vx[id] = (int)Math.Round(vx);
                world.vy[id] = (int)Math.Round(vy);
                int oldX = world.x[id], oldY = world.y[id];
                if (!world.TryAdvanceHorizontal(id, lastX, lastY, (SimTerrainQueries)terrain))
                {
                    world.vx[id] = world.vy[id] = 0;
                    return false;
                }
                if (oldX != world.x[id] || oldY != world.y[id]) MarkDirty(id);
                unit.x = world.x[id] / 100f;
                unit.z = world.y[id] / 100f;
                return true;
            }

            // Airborne movement bypasses ground traversal; the world
            // bounds clamp remains a backstop and does not count as contact.
            internal FlightVector AdvanceFlight(ref TrackedUnit unit, FlightVector velocity,
                ref int verticalRemainder, float maxHeightM, ITerrainQueries terrain)
            {
                int id = unit.id;
                int nextX = world.x[id], nextY = world.y[id], altitude = world.z[id];
                SimMath.AdvanceAxis(ref nextX, velocity.X, ref world.rx[id], 0, lastX);
                SimMath.AdvanceAxis(ref nextY, velocity.Y, ref world.ry[id], 0, lastY);
                int ceiling = maxHeightM > 0f
                    ? Centimeters(terrain.HeightAt(nextX / 100, nextY / 100) + maxHeightM) : int.MaxValue;
                SimMath.AdvanceAxis(ref altitude, velocity.Z, ref verticalRemainder, int.MinValue, ceiling);
                SetPosition(id, nextX, nextY);
                world.z[id] = altitude;
                world.vx[id] = nextX == 0 && velocity.X < 0 || nextX == lastX && velocity.X > 0 ? 0 : velocity.X;
                world.vy[id] = nextY == 0 && velocity.Y < 0 || nextY == lastY && velocity.Y > 0 ? 0 : velocity.Y;
                unit.x = nextX / 100f;
                unit.z = nextY / 100f;
                return new FlightVector(world.vx[id], world.vy[id], altitude == ceiling && velocity.Z > 0 ? 0 : velocity.Z);
            }

            public void Remove(int id)
            {
                if (!world.slots.Remove((uint)id)) return;
                int last = world.active[--world.Count];
                world.active[world.denseIndex[id]] = last;
                world.denseIndex[last] = world.denseIndex[id];
                world.free[world.freeCount++] = id;
                index.Remove((uint)id + 1);
                BenchBlockers?.Remove((uint)id + 1);
                world.gameplayRayIndex?.Remove((uint)id + 1);
            }

            private void MarkDirty(int id)
            {
                if (dirty[id]) return;
                dirty[id] = true;
                dirtyIds[dirtyCount++] = id;
            }

            public void Rebuild()
            {
                for (int i = 0; i < dirtyCount; i++)
                {
                    int id = dirtyIds[i];
                    dirty[id] = false;
                    if (SlotOf(id) >= 0)
                    {
                        index.Upsert((uint)id + 1, Around(world.x[id], world.y[id], radiusCm[id]));
                        if (BenchBlockers != null)
                        {
                            var units = world.gameplayOrders;
                            // Include rotated extents, exterior riders, 0.5 m friendly padding
                            // in both local axes, and integer-ray rounding margin.
                            long halfSumMm = units.hitboxHalfWidthMm[id] + units.hitboxHalfLengthMm[id];
                            int reach = (int)((Math.Max(1000L, halfSumMm) + 1029L) / 10);
                            BenchBlockers.Upsert((uint)id + 1, Around(world.x[id], world.y[id], reach));
                        }
                    }
                }
                dirtyCount = 0;
            }

            public int Query(float x, float y, float radius, int[] results, int maxResults)
            {
                Rebuild();
                int centerX = Centimeters(x), centerY = Centimeters(y);
                int reach = Math.Max(0, (int)Math.Ceiling(radius * 100d));
                index.Query(Around(centerX, centerY, reach), candidates);
                int count = 0;
                foreach (uint key in candidates)
                {
                    if (count == maxResults) break;
                    int id = (int)(key - 1);
                    long dx = (long)world.x[id] - centerX;
                    long dy = (long)world.y[id] - centerY;
                    long limit = (long)reach + radiusCm[id];
                    if (dx * dx + dy * dy <= limit * limit)
                        results[count++] = world.denseIndex[id];
                }
                return count;
            }

            internal void QueryBounds(BoundsCm area, List<uint> results, out int candidateCount)
            {
                Rebuild();
                index.Query(area, results);
                candidateCount = index.CandidateCount;
                for (int i = 0; i < results.Count; i++)
                    results[i]--;
            }

            // Air phases rebuild once before steering and once before contact.
            internal void QueryAirBounds(BoundsCm area, List<uint> results) => index.Query(area, results);

            private static BoundsCm Around(int x, int y, int radius) => new BoundsCm(
                (int)Math.Max(int.MinValue, (long)x - radius), (int)Math.Max(int.MinValue, (long)y - radius),
                (int)Math.Min(int.MaxValue, (long)x + radius), (int)Math.Min(int.MaxValue, (long)y + radius));
        }
    }
}
