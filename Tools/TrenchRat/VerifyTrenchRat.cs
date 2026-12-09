using System;
using System.Collections.Generic;

// Headless trench-rat behavior checks. Mirrors OrdersDriver's TrenchRat
// setup against the real OrderBook (no Unity): 5s Hide wait in the
// trench (feet -3, head below -1), swap to Idle, rise to the sit and
// fire, Idle sit-and-fire, Hide seeks bottom, AttackMove holds the
// trench to fire. C# 5 only (CodeDom compile).
// The tank is an unarmed bullet sponge: this verifies movement and
// stance, not lethality (see Tools/BalanceMatrix for that).
namespace OCP
{
    internal sealed class TrenchSim
    {
        public MapData map;
        public UnitTracker tracker;
        public FlowField flow;
        public OrderBook book;
        public float clock;
        public int firedTotal;
        public float maxShotDist;

        public static MapData CreateDefaultMap()
        {
            var map = new MapData(700, 700);
            map.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            map.TrenchLine(250f, 300f, 450f, 300f, true);
            return map;
        }

        public TrenchSim(IDirectRayResolver directRays = null)
            : this(CreateDefaultMap(), directRays)
        {
        }

        public TrenchSim(MapData map, IDirectRayResolver directRays)
        {
            this.map = map;
            int cells = (700 + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (700 + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, map, tracker, flow, 1234u, null, directRays: directRays);
            clock = 0f;
            firedTotal = 0;
            maxShotDist = 0f;
        }

        public void Tick(float dt)
        {
            clock += dt;
            book.Tick(dt, clock);
            List<FiredShot> fired = book.FiredShots;
            firedTotal += fired.Count;
            for (int i = 0; i < fired.Count; i++)
            {
                if (fired[i].dist > maxShotDist)
                    maxShotDist = fired[i].dist;
            }
        }

        public int SpawnInf(float x, float z, int side)
        {
            int id = tracker.Add(x, z, 0f, 0.5f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10f;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 2.5f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            SlotArgs[] slots = new SlotArgs[1];
            var sl = new SlotArgs();
            sl.damage = 8.33f;
            sl.period = 2f;
            sl.maxRange = 500f;
            sl.sigma = DirectAim.SigmaFromAccuracy(0.6f, 300f);
            sl.traverseHalfRad = 0.3926991f;
            sl.traverseRadS = 2.0943951f;
            sl.mountDirRad = 0f;
            sl.avoidInfantry = false;
            slots[0] = sl;
            a.slots = slots;
            book.Spawn(id, a);
            return id;
        }

        public int SpawnTank(float x, float z, int side)
        {
            int id = tracker.Add(x, z, 0f, 3f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Vehicle;
            a.hp = 200f;
            a.radius = 3f;
            a.topY = 3f;
            a.topSpeed = 8f;
            a.rotRadS = 1f;
            a.turnRadius = 8f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.slots = new SlotArgs[0];
            book.Spawn(id, a);
            return id;
        }
    }

    public static class TrenchRatVerify
    {
        const float Dt = 1f / 30f;
        static int failures;
        static IDirectRayResolver simRays;

        public static int Run(IDirectRayResolver directRays = null)
        {
            simRays = directRays;
            failures = 0;
            ScenarioHoldAndEngage();
            ScenarioSitAndFire();
            ScenarioHideSeeksBottom();
            ScenarioFireHoldsTrench();
            simRays = null;
            Console.WriteLine(failures == 0 ? "TRENCHRAT OK" : "TRENCHRAT FAIL (" + failures + ")");
            return failures;
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static int FindFloor(MapData map, int x)
        {
            for (int z = 294; z <= 306; z++)
            {
                if (map.HeightAt(x, z) <= -2)
                    return z;
            }
            return -1;
        }

        static bool AllIdle(OrderBook book, List<int> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!book.IsAlive(id))
                    continue;
                if (book.GetOrder(id) != UnitOrder.Idle)
                    return false;
            }
            return true;
        }

        static void Positions(TrenchSim sim, List<int> ids, float[] xs, float[] zs)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                TrackedUnit u;
                sim.tracker.TryGet(ids[i], out u);
                xs[i] = u.x;
                zs[i] = u.z;
            }
        }

        static float MeanDisplacement(TrenchSim sim, List<int> ids, float[] xs, float[] zs)
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!sim.book.IsAlive(id))
                    continue;
                TrackedUnit u;
                sim.tracker.TryGet(id, out u);
                float dx = u.x - xs[i];
                float dz = u.z - zs[i];
                sum += (float)Math.Sqrt(dx * dx + dz * dz);
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }

        static float HeadY(OrderBook book, int id)
        {
            float head = book.BaseY(id) + 2f;
            if (book.IsKneeling(id))
                head -= 1f;
            return head;
        }

        static bool FeetOnFloor(OrderBook book, int id)
        {
            float baseY = book.BaseY(id);
            return baseY > -3.5f && baseY < -2.5f;
        }

        static bool HeadBelowRim(OrderBook book, int id)
        {
            return HeadY(book, id) <= -0.9f;
        }

        static void ScenarioHoldAndEngage()
        {
            Console.WriteLine("A: 5s trench wait, rise to the sit, fire");
            TrenchSim sim = new TrenchSim(simRays);
            int tank = sim.SpawnTank(350f, 600f, 1);
            sim.book.SetIdle(tank);
            List<int> ids = new List<int>();
            for (int x = 340; x <= 360 && ids.Count < 5; x += 5)
            {
                int floor = FindFloor(sim.map, x);
                if (floor < 0)
                    continue;
                int id = sim.SpawnInf(x + 0.5f, floor + 0.5f, 0);
                ids.Add(id);
                // Wait to move: Hide pins feet to the floor (no Idle
                // sit-easing) so the team is visibly held in the trench.
                sim.book.SetHide(id);
            }
            Check("5 infantry placed", ids.Count == 5, ids.Count + " placed");
            float[] sx = new float[ids.Count];
            float[] sz = new float[ids.Count];
            Positions(sim, ids, sx, sz);
            float wait = 0f;
            float waitDrift = 0f;
            bool feetKept = true;
            bool headKept = true;
            while (wait < 5f)
            {
                sim.Tick(Dt);
                wait += Dt;
                float d = MeanDisplacement(sim, ids, sx, sz);
                if (d > waitDrift)
                    waitDrift = d;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!sim.book.IsAlive(ids[i]))
                        continue;
                    if (!FeetOnFloor(sim.book, ids[i]))
                        feetKept = false;
                    if (!HeadBelowRim(sim.book, ids[i]))
                        headKept = false;
                }
            }
            Check("5s trench wait stable (<1m)", waitDrift < 1f, waitDrift.ToString("F2") + "m");
            Check("feet stay on -3 through wait", feetKept, "BaseY in (-3.5,-2.5)");
            Check("head stays below -1 through wait", headKept, "head <= -0.9");
            bool stillHide = true;
            for (int i = 0; i < ids.Count; i++)
            {
                if (sim.book.IsAlive(ids[i]) && sim.book.GetOrder(ids[i]) != UnitOrder.Hide)
                    stillHide = false;
            }
            Check("still Hide after wait", stillHide, "");
            Check("Hide never fires during wait", sim.firedTotal == 0, sim.firedTotal + " shots");
            // Swap to Idle: sit-easing should lift feet from the floor to
            // rim-1 with no 2D travel, so the markers stay over the trench.
            for (int i = 0; i < ids.Count; i++)
            {
                if (sim.book.IsAlive(ids[i]))
                    sim.book.SetIdle(ids[i]);
            }
            Positions(sim, ids, sx, sz);
            float t = 0f;
            while (t < 30f && !AllRisen(sim.book, ids))
            {
                sim.Tick(Dt);
                t += Dt;
            }
            Check("all risen to the sit (rim-1)", AllRisen(sim.book, ids), "t=" + t.ToString("F1") + "s");
            float wander = MeanDisplacement(sim, ids, sx, sz);
            Check("markers stay over the trench (<1m)", wander < 1f, wander.ToString("F2") + "m");
            Check("order still Idle after rise", AllIdle(sim.book, ids), "");
            int firedBefore = sim.firedTotal;
            float e = 0f;
            while (e < 5f)
            {
                sim.Tick(Dt);
                e += Dt;
            }
            int fired = sim.firedTotal - firedBefore;
            Check("team fires from the sit", fired > 0, fired + " shots in 5s");
        }

        static bool AllRisen(OrderBook book, List<int> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!book.IsAlive(id))
                    continue;
                float baseY = book.BaseY(id);
                if (baseY < -1.6f || baseY > -0.4f)
                    return false;
            }
            return true;
        }

        static void ScenarioSitAndFire()
        {
            Console.WriteLine("B: Idle sits half-in and fires out");
            TrenchSim sim = new TrenchSim(simRays);
            int floor = FindFloor(sim.map, 350);
            int id = sim.SpawnInf(350.5f, floor + 0.5f, 0);
            int tank = sim.SpawnTank(350f, 400f, 1);
            sim.book.SetIdle(tank);
            sim.book.SetIdle(id);
            float t = 0f;
            while (t < 8f)
            {
                sim.Tick(Dt);
                t += Dt;
            }
            float baseY = sim.book.BaseY(id);
            int terrain = sim.map.HeightAt(350, floor);
            Check("sits at rim-1", baseY > -1.6f && baseY < -0.4f,
                "baseY=" + baseY.ToString("F2") + " floor=" + terrain);
            Check("fired while sitting", sim.firedTotal > 0, sim.firedTotal + " shots");
            Check("rays escape trench", sim.maxShotDist > 50f,
                sim.maxShotDist.ToString("F0") + "m max");
            Check("survived", sim.book.IsAlive(id), "");
        }

        static void ScenarioHideSeeksBottom()
        {
            Console.WriteLine("C: Hide walks to trench bottom and holds");
            TrenchSim sim = new TrenchSim(simRays);
            int id = sim.SpawnInf(350.5f, 285.5f, 0);
            sim.book.SetHide(id);
            float t = 0f;
            int minH = 0;
            bool arrived = false;
            while (t < 60f)
            {
                sim.Tick(Dt);
                t += Dt;
                TrackedUnit u;
                sim.tracker.TryGet(id, out u);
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
            TrackedUnit h0;
            sim.tracker.TryGet(id, out h0);
            float hold = 0f;
            float drift = 0f;
            while (hold < 3f)
            {
                sim.Tick(Dt);
                hold += Dt;
                TrackedUnit u;
                sim.tracker.TryGet(id, out u);
                float dx = u.x - h0.x;
                float dz = u.z - h0.z;
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d > drift)
                    drift = d;
            }
            TrackedUnit h1;
            sim.tracker.TryGet(id, out h1);
            Check("holds at bottom (<1m)", drift < 1f, drift.ToString("F2") + "m at ("
                + h1.x.ToString("F1") + "," + h1.z.ToString("F1") + ") h="
                + sim.map.HeightAt((int)h1.x, (int)h1.z));
            Check("Hide never fires", sim.firedTotal == 0, sim.firedTotal + " shots");
            Check("order still Hide", sim.book.GetOrder(id) == UnitOrder.Hide, "");
        }

        static void ScenarioFireHoldsTrench()
        {
            Console.WriteLine("D: AttackMove fires from the trench, feet stay in");
            TrenchSim sim = new TrenchSim(simRays);
            int floor = FindFloor(sim.map, 350);
            int id = sim.SpawnInf(350.5f, floor + 0.5f, 0);
            int tank = sim.SpawnTank(350f, 400f, 1);
            sim.book.SetIdle(tank);
            // Sit first: Idle in the trench eases to rim-1 (legs in).
            sim.book.SetIdle(id);
            float t = 0f;
            while (t < 4f)
            {
                sim.Tick(Dt);
                t += Dt;
            }
            TrackedUnit start;
            sim.tracker.TryGet(id, out start);
            float startX = start.x;
            float startZ = start.z;
            TrackedUnit tu;
            sim.tracker.TryGet(tank, out tu);
            sim.book.SetAttackMove(id, tu.x, tu.z);
            int firedBefore = sim.firedTotal;
            float e = 0f;
            while (e < 8f)
            {
                sim.Tick(Dt);
                e += Dt;
            }
            int fired = sim.firedTotal - firedBefore;
            Check("fires on AttackMove from trench", fired > 0, fired + " shots in 8s");
            TrackedUnit u;
            sim.tracker.TryGet(id, out u);
            float dx = u.x - startX;
            float dz = u.z - startZ;
            float moved = (float)Math.Sqrt(dx * dx + dz * dz);
            Check("holds position to fire (<2m)", moved < 2f, moved.ToString("F2") + "m");
            float feet = sim.book.BaseY(id);
            int ground = sim.map.HeightAt((int)u.x, (int)u.z);
            Check("feet remain in the trench (BaseY<=-0.5)", feet <= -0.5f,
                "BaseY=" + feet.ToString("F2") + " ground=" + ground);
            Check("order still AttackMove", sim.book.GetOrder(id) == UnitOrder.AttackMove, "");
        }
    }
}
