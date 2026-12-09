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

        public ArmorSim(uint seed, IDirectRayResolver directRays = null)
        {
            map = new MapData(400, 400);
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            int cells = (400 + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (400 + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, map, tracker, flow, seed, null, directRays: directRays);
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
            ScenarioBoxGeometry();
            ScenarioTerrainOcclusion();
            ScenarioFlatSubtracts();
            ScenarioChipFloor();
            ScenarioFrontalStacks();
            Console.WriteLine(failures == 0 ? "ARMOR OK" : "ARMOR FAIL (" + failures + ")");
            return failures;
        }

        static void ScenarioBoxGeometry()
        {
            var shots = new[]
            {
                new DirectShot { ox = 0.9f, oy = 4f, oz = 1.9f, dy = -1f, maxDistance = 10f,
                    baseDamage = 10f, excludeIndex = -1, coverMultiplier = 1f },
                new DirectShot { ox = 1.1f, oy = 4f, oz = 0f, dy = -1f, maxDistance = 10f,
                    baseDamage = 10f, excludeIndex = -1, coverMultiplier = 1f },
                new DirectShot { ox = -6f, oy = 2f, oz = 2f, dx = 1f, maxDistance = 20f,
                    baseDamage = 10f, excludeIndex = -1, coverMultiplier = 1f },
                new DirectShot { ox = -6f, oy = 2f, oz = 2.1f, dx = 1f, maxDistance = 20f,
                    baseDamage = 10f, excludeIndex = -1, coverMultiplier = 1f },
                new DirectShot { ox = 9f, oy = 1f, oz = -6f, dz = 1f, maxDistance = 20f,
                    baseDamage = 10f, excludeIndex = -1, coverMultiplier = 1f }
            };
            var bodies = new[] {
                new CombatBody { halfWidth = 1f, halfLength = 2f, topY = 2f },
                new CombatBody { x = 8f, halfWidth = 2f, halfLength = 1f, topY = 2f }
            };
            var heights = new[] { 1f, 0f };
            var hits = new DirectHit[shots.Length];
            var indexed = new DirectHit[shots.Length];
            var rng = new XorShift(1234u);
            var gridRng = new XorShift(1234u);
            var grid = new DirectFire.DirectGrid {
                minX = -8f, minZ = -8f, cellSize = 8f, nx = 2, nz = 2,
                cellStart = new int[5], cellCursor = new int[4],
                cellEntries = new int[8], overflow = new int[2]
            };
            LegacyDirectRayResolver.Instance.Resolve(shots, shots.Length, bodies, bodies.Length,
                null, null, 0f, heights, null, ref grid, ref rng, hits, float.PositiveInfinity);
            DirectFire.BuildGrid(bodies, bodies.Length, ref grid);
            DirectFire.ResolveGrid(shots, shots.Length, bodies, bodies.Length, null, null, 0f,
                heights, null, ref grid, ref gridRng, indexed);
            Check("corner ray hits raised box", hits[0].bodyIndex == 0 &&
                Math.Abs(hits[0].distance - 1f) < 0.0001f, "impact distance 1 m");
            Check("width and length are independent", hits[1].bodyIndex == -1 &&
                hits[2].bodyIndex == 0 && hits[3].bodyIndex == -1, "width miss, length boundary hit, length miss");
            Check("grid includes box protruding beyond grid edge", hits[4].bodyIndex == 1 &&
                grid.overflowCount == 1, "ray runs outside the grid");
            for (var i = 0; i < hits.Length; i++)
                Check("grid matches brute ray " + i, hits[i].bodyIndex == indexed[i].bodyIndex &&
                    hits[i].distance == indexed[i].distance && hits[i].damage == indexed[i].damage, "seed 1234");
        }

        static void ScenarioTerrainOcclusion()
        {
            var map = new MapData(16, 8);
            map.SetCell(5, 2, TerrainType.Even, 3);
            var ray = new DirectShot { ox = 2.5f, oy = 2f, oz = 2.5f, dx = 1f, maxDistance = 12f };
            Check("ridge stops direct ray at its face",
                Math.Abs(map.FirstBlocker(ray, 12f) - 2.5f) < 0.0001f, "expected 2.5 m");
            Check("terrain behind a hit cannot stop the shot",
                float.IsPositiveInfinity(map.FirstBlocker(ray, 2f)), "ray ends before ridge");
            var shots = new[] { ray };
            var bodies = new[] { new CombatBody { x = 9f, z = 2.5f, halfWidth = 0.5f, halfLength = 0.5f, topY = 3f } };
            var brute = new DirectHit[1];
            var indexed = new DirectHit[1];
            var rng = new XorShift(1234u);
            var gridRng = new XorShift(1234u);
            var grid = new DirectFire.DirectGrid {
                cellSize = 8f, nx = 2, nz = 1, cellStart = new int[3], cellCursor = new int[2],
                cellEntries = new int[4], overflow = new int[1]
            };
            DirectFire.BuildGrid(bodies, 1, ref grid);
            DirectFire.ResolveBrute(shots, 1, bodies, 1, null, null, 0f, null, null, ref rng, brute,
                occlusion: map);
            DirectFire.ResolveGrid(shots, 1, bodies, 1, null, null, 0f, null, null, ref grid, ref gridRng, indexed,
                occlusion: map);
            Check("indexed and brute paths both clip at the ridge",
                brute[0].bodyIndex == -1 && indexed[0].bodyIndex == -1 &&
                Math.Abs(brute[0].distance - 2.5f) < 0.0001f && brute[0].distance == indexed[0].distance,
                "target starts behind the ridge");
            Check("vision agrees with the ray blocker",
                !Vision.HasLineOfSight(map, 2.5f, 2f, 2.5f, 12.5f, 2f, 2.5f), "shared terrain geometry");
            ray.oy = 3f;
            Check("top grazing stays clear for both queries",
                float.IsPositiveInfinity(map.FirstBlocker(ray, 12f)) &&
                Vision.HasLineOfSight(map, 2.5f, 3f, 2.5f, 12.5f, 3f, 2.5f), "height exactly 3 m");
            map.SetCell(5, 2, TerrainType.Even, 0);
            ray.oy = 2f;
            Check("terrain edit clears the same ray",
                float.IsPositiveInfinity(map.FirstBlocker(ray, 12f)), "ridge lowered to datum");
            map.SetCell(2, 2, TerrainType.Even, -3);
            ray.oy = -1f;
            ray.dx = 0f;
            ray.dy = -1f;
            Check("vertical ray in depression reaches local ground",
                Math.Abs(map.FirstBlocker(ray, 10f) - 2f) < 0.0001f, "starts below datum with 2 m clearance");

            var sim = new ArmorSim(1234u);
            sim.SpawnShooter(100.5f, 100.5f);
            int target = sim.SpawnTarget(150.5f, 100.5f, 0, 0f, 0f);
            sim.map.FillRect(125, 95, 125, 105, TerrainType.Even, 12);
            Drive(sim, 10f);
            Check("live orders fire and ridge absorbs damage",
                sim.firedTotal == 5 && sim.Loss(target) == 0f, "seed 1234, five requested shots");
            sim.map.FillRect(125, 95, 125, 105, TerrainType.Even, 0);
            Drive(sim, 10f);
            Check("live orders see terrain edit without rebuilding",
                sim.firedTotal == 10 && sim.Loss(target) > 0f, "same units and order state");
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
