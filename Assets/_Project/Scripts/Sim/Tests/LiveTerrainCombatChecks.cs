#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using OCP;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;

namespace Sim.Tests
{
    internal static class LiveTerrainCombatChecks
    {
        internal static void Run()
        {
            const uint seed = 1234;
            var ground = new Heightfield(1, 1, new short[201 * 201]);
            var world = new Simulation(2, 100000, 100000, seed, new[] { new UnitType(100, 100, 200, 100) }, ground);
            var rays = new SimTerrainShotOcclusion(world);
            var legacyMap = new MapData(400, 400);
            var tracker = new UnitTracker(8, 0, 0, 8, 50, 50);
            var flow = new OCP.FlowField(0, 0, 10, 40, 40);
            var orders = new OrderBook(8, legacyMap, tracker, flow, seed, null,
                directRays: new OccludedDirectRayResolver(rays));
            int shooter = tracker.Add(100.5f, 100.5f, 1.5707963f, 0.5f);
            int target = tracker.Add(150.5f, 100.5f, -1.5707963f, 0.5f);
            orders.Spawn(shooter, Unit(100.5f, 0, 1.5707963f, new[] {
                new SlotArgs {
                    damage = 8.33f, period = 2f, maxRange = 500f,
                    sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f),
                    traverseHalfRad = 0.3926991f, traverseRadS = 1.5707963f
                }
            }));
            orders.Spawn(target, Unit(150.5f, 1, -1.5707963f, Array.Empty<SlotArgs>()));

            int shots = Drive(orders, 0, 300);
            float clearHP = orders.HP(target);
            Require(shots == 5 && clearHP < 10000f, "clear OrderBook shots damage rectangular hitbox");

            var berm = new SurfacePatch(1, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
                12000, 9500, 13000, 10500, 500, new[] { 0, 0, 0, 0, 1200, 0, 0, 0, 0 });
            world.Step(Array.Empty<Command>(), new[] { berm }, out bool placed);
            Require(placed && rays.HasLineOfSight(100.5f, 1.5f, 100.5f, 150.5f, 1.5f, 100.5f),
                "construction blocks rays independently of visibility");
            shots = Drive(orders, 300, 300);
            Require(shots == 5 && orders.HP(target) == clearHP,
                "authoritative berm absorbs five OrderBook shots without rebuilding the client");
            Console.WriteLine("Live OrderBook verified against edited Sim terrain.");
        }

        private static SpawnArgs Unit(float x, int side, float yaw, SlotArgs[] slots) =>
            new SpawnArgs {
                x = x, z = 100.5f, yaw = yaw, side = side, radius = 0.5f, hitboxWidth = 1f,
                hitboxLength = 1f, topY = 2f, hp = 10000f, topSpeed = 1.67f, rotRadS = 2.0943951f,
                domain = DirectFireDomain.Infantry, slots = slots
            };

        private static int Drive(OrderBook book, int start, int ticks)
        {
            const float dt = 1f / 30f;
            int shots = 0;
            for (int i = start; i < start + ticks; i++)
            {
                book.Tick(dt, (i + 1) * dt);
                shots += book.FiredShots.Count;
            }
            return shots;
        }

        private static void Require(bool accepted, string message)
        {
            if (!accepted) throw new InvalidOperationException(message);
        }
    }
}
#endif
