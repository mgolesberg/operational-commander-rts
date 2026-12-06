using System;
using System.Collections.Generic;

// Headless flat-armor checks: AoE-style integer subtraction with a
// 1-chip floor, tanks-only frontal percentage stacking on top.
// Same CodeDom pattern as Tools/UnitCommands. C# 5 only.
namespace OCP
{
    internal sealed class ArmorSim
    {
        public MapData map;
        public UnitTracker tracker;
        public FlowField flow;
        public OrderBook book;
        public float clock;
        public int firedTotal;

        public ArmorSim(uint seed)
        {
            map = new MapData(400, 400);
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            int cells = (400 + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (400 + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, map, tracker, flow, seed, null);
            clock = 0f;
            firedTotal = 0;
        }

        public void Tick(float dt)
        {
            clock += dt;
            book.Tick(dt, clock);
            firedTotal += book.FiredShots.Count;
        }

        public int SpawnShooter(float x, float z)
        {
            int id = tracker.Add(x, z, 1.5707963f, 0.5f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = 1.5707963f;
            a.side = 0;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000f;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 1.67f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.armorDirect = 0;
            a.armorBlast = 0;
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

        // Unarmed target: never shoots back, so the shooter's stream is
        // identical across sims with the same seed. Faced at the shooter
        // (tracker yaw -90deg) so frontal-arc checks read frontal.
        public int SpawnTarget(float x, float z, int directArmor, float minRed, float maxRed)
        {
            int id = tracker.Add(x, z, -1.5707963f, 0.5f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = -1.5707963f;
            a.side = 1;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10f;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 1.67f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = minRed;
            a.armorMax = maxRed;
            a.armorDirect = directArmor;
            a.armorBlast = 0;
            a.slots = new SlotArgs[0];
            book.Spawn(id, a);
            book.SetHP(id, 10000f);
            return id;
        }

        public float Loss(int id)
        {
            return 10000f - book.HP(id);
        }
    }

    public static class ArmorVerify
    {
        const float Dt = 1f / 30f;
        static int failures;

        public static int Run()
        {
            failures = 0;
            ScenarioFlatSubtracts();
            ScenarioChipFloor();
            ScenarioFrontalStacks();
            Console.WriteLine(failures == 0 ? "ARMOR OK" : "ARMOR FAIL (" + failures + ")");
            return failures;
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static void Drive(ArmorSim sim, float seconds)
        {
            float t = 0f;
            while (t < seconds)
            {
                sim.Tick(Dt);
                t += Dt;
            }
        }

        static void ScenarioFlatSubtracts()
        {
            Console.WriteLine("A: flat armor subtracts per hit");
            ArmorSim bare = new ArmorSim(1234u);
            bare.SpawnShooter(100.5f, 100.5f);
            int t0 = bare.SpawnTarget(150.5f, 100.5f, 0, 0f, 0f);
            Drive(bare, 10f);
            ArmorSim armored = new ArmorSim(1234u);
            armored.SpawnShooter(100.5f, 100.5f);
            int t3 = armored.SpawnTarget(150.5f, 100.5f, 3, 0f, 0f);
            Drive(armored, 10f);
            Check("same shot count", bare.firedTotal == armored.firedTotal && bare.firedTotal > 0,
                bare.firedTotal + " vs " + armored.firedTotal);
            float saved = bare.Loss(t0) - armored.Loss(t3);
            float expect = 3f * bare.firedTotal;
            Check("saves 3 per shot", Math.Abs(saved - expect) < 0.05f,
                "saved=" + saved.ToString("F2") + " expect=" + expect.ToString("F2"));
        }

        static void ScenarioChipFloor()
        {
            Console.WriteLine("B: armor past max roll still chips 1");
            ArmorSim sim = new ArmorSim(1234u);
            sim.SpawnShooter(100.5f, 100.5f);
            int t = sim.SpawnTarget(150.5f, 100.5f, 100, 0f, 0f);
            Drive(sim, 10f);
            Check("fired", sim.firedTotal > 0, sim.firedTotal + " shots");
            Check("every hit chips exactly 1", Math.Abs(sim.Loss(t) - sim.firedTotal) < 0.001f,
                "loss=" + sim.Loss(t).ToString("F2"));
        }

        static void ScenarioFrontalStacks()
        {
            Console.WriteLine("C: tank frontal rolls on top of flat, front arc only");
            ArmorSim flat = new ArmorSim(1234u);
            flat.SpawnShooter(100.5f, 100.5f);
            int tf = flat.SpawnTarget(150.5f, 100.5f, 2, 0f, 0f);
            Drive(flat, 10f);
            ArmorSim tank = new ArmorSim(1234u);
            tank.SpawnShooter(100.5f, 100.5f);
            int tt = tank.SpawnTarget(150.5f, 100.5f, 2, 0.5f, 0.9f);
            Drive(tank, 10f);
            Check("same shot count", flat.firedTotal == tank.firedTotal && flat.firedTotal > 0,
                flat.firedTotal + " vs " + tank.firedTotal);
            Check("frontal takes less", tank.Loss(tt) < flat.Loss(tf),
                "tank=" + tank.Loss(tt).ToString("F2") + " flat=" + flat.Loss(tf).ToString("F2"));
            Check("frontal still chips", tank.Loss(tt) > 0f,
                "tank=" + tank.Loss(tt).ToString("F2"));
        }
    }
}
