using System;
using System.IO;
using Sim.Core;
using Sim.Protocol;

namespace OCP
{
    public static class TrenchRatVerify
    {
        const float X = 350.5f;
        const float Z = 298.5f;
        const float Floor = -3f;
        const float FiringBase = -1.64f;

        public static int Run()
        {
            try
            {
                IdleAndQuietOrders();
                QuietMoveLeavesFromCurrentHeight();
                AttackMoveEngagesAcrossLip();
                AttackMoveLeaves(clearButOutOfPitch: false);
                AttackMoveLeaves(clearButOutOfPitch: true);
            }
            catch (InvalidOperationException error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
            Console.WriteLine("TRENCHRAT OK");
            return 0;
        }

        static GameplaySim Fixture() => GameplaySim.TrenchRat(1234, 8);

        static int Infantry(GameplaySim sim, float yaw = 0f, bool limitPitch = false)
        {
            Require(sim.map.HeightAt((int)X, (int)Z) == Floor, "spawn on the 3 m floor");
            return sim.Spawn(new SpawnArgs
            {
                x = X, z = Z, yaw = yaw, side = 0, domain = DirectFireDomain.Infantry,
                hp = 10000, radius = 0.5f, topY = 2f, topSpeed = 2.5f, rotRadS = 2.0943951f,
                slots = new[] { new SlotArgs
                {
                    damage = 1000, period = 1f, maxRange = 300f, traverseHalfRad = 0.3926991f,
                    traverseRadS = 2.0943951f, limitElevation = limitPitch,
                    minElevationRad = -0.03f, maxElevationRad = 0.03f, elevationRadS = 3f
                } }
            });
        }

        static int Target(GameplaySim sim, float z, float height = 3f)
        {
            return sim.Spawn(new SpawnArgs
            {
                x = X, z = z, side = 1, domain = DirectFireDomain.Vehicle,
                hp = 200000, radius = 1.5f, topY = height, slots = Array.Empty<SlotArgs>()
            });
        }

        static void IdleAndQuietOrders()
        {
            var sim = Fixture();
            int infantry = Infantry(sim);
            int target = Target(sim, 400f);
            sim.Order(infantry, UnitOrder.HoldFire);
            sim.Step(50);
            Require(Near(sim.View.BaseY(infantry), Floor) && sim.firedTotal == 0 && AtSpawn(sim, infantry),
                "50 Hold Fire ticks at the floor, with zero drift or shots");

            sim.Order(infantry, UnitOrder.Idle);
            for (int tick = 1; tick <= 14; tick++)
            {
                Require(Near(sim.View.BaseY(infantry), Math.Min(FiringBase, Floor + tick * 0.1f)) &&
                    AtSpawn(sim, infantry), "Idle rises at 10 cm per tick without horizontal movement");
                if (tick < 14) sim.Step();
            }
            sim.Step(20);
            Require(Near(sim.View.BaseY(infantry) + 2f, 0.36f) && sim.View.HP(target) < 200000,
                "Idle exposes 36 cm and lands a shot over the lip");
            sim.Order(infantry, UnitOrder.HoldFire);
            Require(Near(sim.View.BaseY(infantry), FiringBase - 0.1f), "Hold Fire starts lowering immediately");
            sim.Step(15);
            Require(Near(sim.View.BaseY(infantry), Floor), "Hold Fire returns to the floor");

            sim = GameplaySim.Flat(700, 700, 1234, 1);
            var heights = new int[16 * 4];
            for (int x = 1; x < 15; x++)
                heights[16 + x] = heights[32 + x] = -300;
            Require(sim.world.TryConstructTerrain(new[] { new SurfacePatch(1, FeatureKind.Trench, 0, 0,
                SurfaceFlags.BlocksRays, 34500, 29700, 36000, 30000, 100, heights) }),
                "construct the straight Quiet Move lane");
            sim.world.PublishNavigation(sim.world.TerrainRevision);
            infantry = Infantry(sim, MathF.PI / 2f);
            sim.Step(14);
            sim.Order(infantry, UnitOrder.Move, X + 5f, Z);
            Require(Near(sim.View.BaseY(infantry), FiringBase - 0.1f), "in-trench Quiet Move starts lowering immediately");
            sim.Step(35);
            Require(Near(sim.View.BaseY(infantry), Floor) && Math.Abs(sim.Pose(infantry).x - (X + 5f)) <= 2f &&
                sim.View.GetOrder(infantry) == UnitOrder.HoldFire && sim.firedTotal == 0,
                "Quiet Move along the floor arrives in Hold Fire and stays silent");
            Console.WriteLine("  Idle: 14 ticks to 36 cm exposure and a cross-lip hit. Quiet Move and Hold Fire: -3.00 m.");
        }

        static void AttackMoveEngagesAcrossLip()
        {
            var sim = Fixture();
            int infantry = Infantry(sim, MathF.PI / 2f);
            int target = Target(sim, 400f);
            sim.Order(infantry, UnitOrder.HoldFire);
            sim.Order(infantry, UnitOrder.AttackMove, X, 280f);
            sim.Step(45);
            Require(AtSpawn(sim, infantry) && Near(sim.View.BaseY(infantry), FiringBase) &&
                sim.View.HP(target) < 200000 && sim.firedTotal > 0,
                "Attack Move rises from the floor, turns into arc and hits across the lip without leaving");
            sim.Order(target, UnitOrder.Delete);
            sim.Step(50);
            Require(sim.Pose(infantry).z < 294f && Near(sim.View.BaseY(infantry), 0f),
                "Attack Move resumes after the target is gone");
            Console.WriteLine("  Attack Move: off-arc target hit from the firing position, then departure on target loss.");
        }

        static void QuietMoveLeavesFromCurrentHeight()
        {
            var sim = Fixture();
            int infantry = Infantry(sim, MathF.PI);
            sim.Step(8);
            float startHeight = sim.View.BaseY(infantry);
            Require(Near(startHeight, -2.2f), "Quiet Move starts partway up the Idle climb");
            sim.Order(infantry, UnitOrder.Move, X, 280f);
            for (int i = 0; i < 40; i++)
            {
                Require(sim.View.BaseY(infantry) >= startHeight - 0.01f, "outbound Quiet Move keeps its height before climbing");
                sim.Step();
            }
            Require(sim.Pose(infantry).z < 296f && Near(sim.View.BaseY(infantry), 0f) && sim.firedTotal == 0,
                "Quiet Move climbs the south side without firing");
            Console.WriteLine("  Quiet Move: exits from a partial rise at -2.20 m and climbs to grade.");
        }

        static void AttackMoveLeaves(bool clearButOutOfPitch)
        {
            var sim = Fixture();
            int infantry = Infantry(sim, MathF.PI, limitPitch: clearButOutOfPitch);
            if (clearButOutOfPitch)
                Target(sim, 309f, 40f);
            else
            {
                Target(sim, 330f);
                var berm = new SurfacePatch(2, FeatureKind.Berm, 0, 0, SurfaceFlags.BlocksRays,
                    34900, 30900, 35200, 31200, 100,
                    new[] { 0, 0, 0, 0, 0, 300, 300, 0, 0, 300, 300, 0, 0, 0, 0, 0 });
                Require(sim.Construct(berm), "berm blocks the north sightline");
            }
            sim.Order(infantry, UnitOrder.HoldFire);
            sim.Order(infantry, UnitOrder.AttackMove, X, 283f);
            sim.Step(12);
            Require(AtSpawn(sim, infantry) && Near(sim.View.BaseY(infantry), -1.7f),
                "Attack Move climbs before any traveling");
            sim.Step();
            Require(AtSpawn(sim, infantry) && Near(sim.View.BaseY(infantry), FiringBase),
                "the first tick at firing height checks for targets without traveling");

            using var checkpoint = new MemoryStream();
            sim.world.WriteCheckpoint(checkpoint);
            checkpoint.Position = 0;
            var restored = Simulation.ReadCheckpoint(checkpoint, sim.world.BaseTerrain);
            sim.Step();
            restored.Step(Array.Empty<Command>());
            Require(sim.Pose(infantry).z < Z && Near(sim.View.BaseY(infantry), FiringBase) && sim.firedTotal == 0,
                "next tick travels from the firing position after finding no legal shot");
            Require(sim.world.ComputeStateHash().AsSpan().SequenceEqual(restored.ComputeStateHash()),
                "checkpoint taken after the check resumes on the same tick");

            for (int i = 0; i < 25 && sim.Pose(infantry).z > 296f; i++)
            {
                sim.Step();
                Require(sim.View.BaseY(infantry) >= FiringBase - 0.01f,
                    "departure never lowers infantry back to the floor");
            }
            Require(sim.Pose(infantry).z <= 296f, $"crosses the south trench wall (z={sim.Pose(infantry).z:F2})");
            Console.WriteLine("  Attack Move: one tick at firing height, then leaves without dropping (" +
                (clearButOutOfPitch ? "target outside pitch limits" : "terrain-blocked target") + ").");
        }

        static bool AtSpawn(GameplaySim sim, int id) =>
            Near(sim.Pose(id).x, X) && Near(sim.Pose(id).z, Z);

        static bool Near(float actual, float expected) => Math.Abs(actual - expected) < 0.011f;

        static void Require(bool pass, string detail)
        {
            if (!pass)
                throw new InvalidOperationException("Trench Rat: " + detail);
        }
    }
}
