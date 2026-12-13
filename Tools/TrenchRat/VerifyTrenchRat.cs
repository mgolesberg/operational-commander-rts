using System;
using System.Collections.Generic;

// Headless trench-rat behavior checks. Mirrors OrdersDriver's TrenchRat
// setup against the Simulation command path (no Unity): 5s Hide wait in the
// trench (feet -3, head below -1), swap to Idle, rise to the sit and
// fire, Idle sit-and-fire, Hide seeks bottom, AttackMove holds the
// trench to fire. C# 5 only (CodeDom compile).
// The tank is an unarmed bullet sponge: this verifies movement and
// stance, not lethality (see Tools/BalanceMatrix for that).
namespace OCP
{
    public static class TrenchRatVerify
    {
        const float Dt = 1f / 10f;
        static int failures;

        public static int Run()
        {
            failures = 0;
            ScenarioHoldAndEngage();
            ScenarioSitAndFire();
            ScenarioHideSeeksBottom();
            ScenarioFireHoldsTrench();
            Console.WriteLine(failures == 0 ? "TRENCHRAT OK" : "TRENCHRAT FAIL (" + failures + ")");
            return failures;
        }

        static GameplaySim CreateFixture()
        {
            return GameplaySim.TrenchRat(1234u, 64);
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static int FindFloor(SimTerrainQueries map, int x)
        {
            for (int z = 294; z <= 306; z++)
            {
                if (map.HeightAt(x, z) <= -2)
                    return z;
            }
            return -1;
        }

        static bool AllIdle(IGameplayOrderView view, List<int> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!view.IsAlive(id))
                    continue;
                if (view.GetOrder(id) != UnitOrder.Idle)
                    return false;
            }
            return true;
        }

        static void Positions(GameplaySim sim, List<int> ids, float[] xs, float[] zs)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                TrackedUnit u = sim.Pose(ids[i]);
                xs[i] = u.x;
                zs[i] = u.z;
            }
        }

        static float MeanDisplacement(GameplaySim sim, List<int> ids, float[] xs, float[] zs)
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!sim.View.IsAlive(id))
                    continue;
                TrackedUnit u = sim.Pose(id);
                float dx = u.x - xs[i];
                float dz = u.z - zs[i];
                sum += (float)Math.Sqrt(dx * dx + dz * dz);
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }

        static float HeadY(IGameplayOrderView view, int id)
        {
            float head = view.BaseY(id) + 2f;
            if (view.IsKneeling(id))
                head -= 1f;
            return head;
        }

        static bool FeetOnFloor(IGameplayOrderView view, int id)
        {
            float baseY = view.BaseY(id);
            return baseY > -3.5f && baseY < -2.5f;
        }

        static bool HeadBelowRim(IGameplayOrderView view, int id)
        {
            return HeadY(view, id) <= -0.9f;
        }

        static int SpawnInf(GameplaySim sim, float x, float z, int side)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 2.5f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.slots = new[] { RatGun() };
            return sim.Spawn(a);
        }

        static int SpawnTank(GameplaySim sim, float x, float z, int side)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Vehicle;
            a.hp = 200000;
            a.radius = 3f;
            a.topY = 3f;
            a.topSpeed = 8f;
            a.rotRadS = 1f;
            a.turnRadius = 8f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.slots = new SlotArgs[0];
            return sim.Spawn(a);
        }

        static SlotArgs RatGun()
        {
            var sl = new SlotArgs();
            sl.damage = 8330;
            sl.period = 2f;
            sl.maxRange = 500f;
            sl.sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f);
            sl.traverseHalfRad = 0.3926991f;
            sl.traverseRadS = 2.0943951f;
            sl.mountDirRad = 0f;
            sl.avoidInfantry = false;
            return sl;
        }

        static void ScenarioHoldAndEngage()
        {
            Console.WriteLine("A: 5s trench wait, rise to the sit, fire");
            GameplaySim sim = CreateFixture();
            // Spawn everything before the first order: every Order steps the
            // world, and Simulation forbids post-tick spawns.
            int tank = SpawnTank(sim, 350f, 600f, 1);
            List<int> ids = new List<int>();
            for (int x = 340; x <= 360 && ids.Count < 5; x += 5)
            {
                int floor = FindFloor(sim.map, x);
                if (floor < 0)
                    continue;
                ids.Add(SpawnInf(sim, x + 0.5f, floor + 0.5f, 0));
            }
            Check("5 infantry placed", ids.Count == 5, ids.Count + " placed");
            foreach (int id in ids)
            {
                // Wait to move: Hide pins feet to the floor (no Idle
                // sit-easing) so the team is visibly held in the trench.
                sim.Order(id, UnitOrder.Hide);
            }
            sim.Order(tank, UnitOrder.Idle);
            // Settle first: every Order steps the world, so units ordered
            // later spent setup ticks as spawn-default Idle and sat up
            // toward the rim. The measured window starts from the settled
            // trench hold, which is what the old tick-free setup observed.
            sim.Step(30);
            sim.firedTotal = 0;
            float[] sx = new float[ids.Count];
            float[] sz = new float[ids.Count];
            Positions(sim, ids, sx, sz);
            float wait = 0f;
            float waitDrift = 0f;
            bool feetKept = true;
            bool headKept = true;
            string firstHeadFail = "";
            while (wait < 5f)
            {
                sim.Step();
                wait += Dt;
                float d = MeanDisplacement(sim, ids, sx, sz);
                if (d > waitDrift)
                    waitDrift = d;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!sim.View.IsAlive(ids[i]))
                        continue;
                    if (!FeetOnFloor(sim.View, ids[i]))
                        feetKept = false;
                    if (!HeadBelowRim(sim.View, ids[i]))
                    {
                        headKept = false;
                        if (firstHeadFail == "")
                        {
                            TrackedUnit u = sim.Pose(ids[i]);
                            firstHeadFail = "id=" + ids[i] + " t=" + wait.ToString("F1") + "s pos=("
                                + u.x.ToString("F2") + "," + u.z.ToString("F2") + ") baseY="
                                + sim.View.BaseY(ids[i]).ToString("F2") + " kneel="
                                + sim.View.IsKneeling(ids[i]) + " order=" + sim.View.GetOrder(ids[i]);
                        }
                    }
                }
            }
            Check("5s trench wait stable (<1m)", waitDrift < 1f, waitDrift.ToString("F2") + "m");
            Check("feet stay on -3 through wait", feetKept, "BaseY in (-3.5,-2.5)");
            Check("head stays below -1 through wait", headKept, "head <= -0.9 " + firstHeadFail);
            bool stillHide = true;
            for (int i = 0; i < ids.Count; i++)
            {
                if (sim.View.IsAlive(ids[i]) && sim.View.GetOrder(ids[i]) != UnitOrder.Hide)
                    stillHide = false;
            }
            Check("still Hide after wait", stillHide, "");
            Check("Hide never fires during wait", sim.firedTotal == 0, sim.firedTotal + " shots");
            // Swap to Idle: sit-easing should lift feet from the floor to
            // rim-1 with no 2D travel, so the markers stay over the trench.
            for (int i = 0; i < ids.Count; i++)
            {
                if (sim.View.IsAlive(ids[i]))
                    sim.Order(ids[i], UnitOrder.Idle);
            }
            Positions(sim, ids, sx, sz);
            float t = 0f;
            while (t < 30f && !AllRisen(sim.View, ids))
            {
                sim.Step();
                t += Dt;
            }
            Check("all risen to the sit (rim-1)", AllRisen(sim.View, ids), "t=" + t.ToString("F1") + "s");
            float wander = MeanDisplacement(sim, ids, sx, sz);
            Check("markers stay over the trench (<1m)", wander < 1f, wander.ToString("F2") + "m");
            Check("order still Idle after rise", AllIdle(sim.View, ids), "");
            int firedBefore = sim.firedTotal;
            float e = 0f;
            while (e < 5f)
            {
                sim.Step();
                e += Dt;
            }
            int fired = sim.firedTotal - firedBefore;
            Check("team fires from the sit", fired > 0, fired + " shots in 5s");
        }

        static bool AllRisen(IGameplayOrderView view, List<int> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!view.IsAlive(id))
                    continue;
                float baseY = view.BaseY(id);
                if (baseY < -1.6f || baseY > -0.4f)
                    return false;
            }
            return true;
        }

        static void ScenarioSitAndFire()
        {
            Console.WriteLine("B: Idle sits half-in and fires out");
            GameplaySim sim = CreateFixture();
            int floor = FindFloor(sim.map, 350);
            int id = SpawnInf(sim, 350.5f, floor + 0.5f, 0);
            int tank = SpawnTank(sim, 350f, 400f, 1);
            sim.Order(tank, UnitOrder.Idle);
            sim.Order(id, UnitOrder.Idle);
            float t = 0f;
            while (t < 8f)
            {
                sim.Step();
                t += Dt;
            }
            float baseY = sim.View.BaseY(id);
            int terrain = sim.map.HeightAt(350, floor);
            Check("sits at rim-1", baseY > -1.6f && baseY < -0.4f,
                "baseY=" + baseY.ToString("F2") + " floor=" + terrain);
            Check("fired while sitting", sim.firedTotal > 0, sim.firedTotal + " shots");
            Check("rays escape trench", sim.maxShotDist > 50f,
                sim.maxShotDist.ToString("F0") + "m max");
            Check("survived", sim.View.IsAlive(id), "");
        }

        static void ScenarioHideSeeksBottom()
        {
            Console.WriteLine("C: Hide walks to trench bottom and holds");
            GameplaySim sim = CreateFixture();
            int id = SpawnInf(sim, 350.5f, 285.5f, 0);
            sim.Order(id, UnitOrder.Hide);
            float t = 0f;
            int minH = 0;
            bool arrived = false;
            while (t < 60f)
            {
                sim.Step();
                t += Dt;
                TrackedUnit u = sim.Pose(id);
                int h = sim.map.HeightAt((int)u.x, (int)u.z);
                if (h < minH)
                    minH = h;
                if (h <= -2)
                {
                    arrived = true;
                    break;
                }
            }
            Check("reached floor (h<=-2)", arrived, "t=" + t.ToString("F1") + "s minH=" + minH);
            TrackedUnit h0 = sim.Pose(id);
            float hold = 0f;
            float drift = 0f;
            while (hold < 3f)
            {
                sim.Step();
                hold += Dt;
                TrackedUnit u = sim.Pose(id);
                float dx = u.x - h0.x;
                float dz = u.z - h0.z;
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d > drift)
                    drift = d;
            }
            TrackedUnit h1 = sim.Pose(id);
            Check("holds at bottom (<1m)", drift < 1f, drift.ToString("F2") + "m at ("
                + h1.x.ToString("F1") + "," + h1.z.ToString("F1") + ") h="
                + sim.map.HeightAt((int)h1.x, (int)h1.z));
            Check("Hide never fires", sim.firedTotal == 0, sim.firedTotal + " shots");
            Check("order still Hide", sim.View.GetOrder(id) == UnitOrder.Hide, "");
        }

        static void ScenarioFireHoldsTrench()
        {
            Console.WriteLine("D: AttackMove fires from the trench, feet stay in");
            GameplaySim sim = CreateFixture();
            int floor = FindFloor(sim.map, 350);
            int id = SpawnInf(sim, 350.5f, floor + 0.5f, 0);
            int tank = SpawnTank(sim, 350f, 400f, 1);
            sim.Order(tank, UnitOrder.Idle);
            // Sit first: Idle in the trench eases to rim-1 (legs in).
            sim.Order(id, UnitOrder.Idle);
            float t = 0f;
            while (t < 4f)
            {
                sim.Step();
                t += Dt;
            }
            TrackedUnit start = sim.Pose(id);
            float startX = start.x;
            float startZ = start.z;
            TrackedUnit tu = sim.Pose(tank);
            sim.Order(id, UnitOrder.AttackMove, tu.x, tu.z);
            int firedBefore = sim.firedTotal;
            float e = 0f;
            while (e < 8f)
            {
                sim.Step();
                e += Dt;
            }
            int fired = sim.firedTotal - firedBefore;
            Check("fires on AttackMove from trench", fired > 0, fired + " shots in 8s");
            TrackedUnit u = sim.Pose(id);
            float dx = u.x - startX;
            float dz = u.z - startZ;
            float moved = (float)Math.Sqrt(dx * dx + dz * dz);
            Check("holds position to fire (<2m)", moved < 2f, moved.ToString("F2") + "m");
            float feet = sim.View.BaseY(id);
            int ground = sim.map.HeightAt((int)u.x, (int)u.z);
            Check("feet remain in the trench (BaseY<=-0.5)", feet <= -0.5f,
                "BaseY=" + feet.ToString("F2") + " ground=" + ground);
            Check("order still AttackMove", sim.View.GetOrder(id) == UnitOrder.AttackMove, "");
        }
    }
}
