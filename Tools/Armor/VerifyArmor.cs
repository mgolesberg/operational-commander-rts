using System;
using Sim.Core;

// Headless flat-armor checks: AoE-style integer subtraction with a
// zero floor, tanks-only frontal percentage stacking on top.
// Every order runs through Simulation.Step; reads go through
// IGameplayOrderView. C# 5 only.
namespace OCP
{
    public static class ArmorVerify
    {
        const float Dt = 1f / 10f;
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

        static SlotArgs ShooterSlot(bool useDispersion)
        {
            var sl = new SlotArgs();
            sl.damage = 8330;
            sl.period = 2f;
            sl.maxRange = 500f;
            sl.sigma = useDispersion ? DirectAim.SigmaFromAccuracy(0.6f, 300f) : 0f;
            sl.traverseHalfRad = 0.3926991f;
            sl.traverseRadS = 2.0943951f;
            sl.mountDirRad = 0f;
            sl.avoidInfantry = false;
            return sl;
        }

        static int SpawnShooter(GameplaySim sim, float x, float z, bool useDispersion = true)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = 1.5707963f;
            a.side = 0;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000000;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 1.67f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.armorDirect = 0;
            a.armorBlast = 0;
            a.slots = new[] { ShooterSlot(useDispersion) };
            return sim.Spawn(a);
        }

        // Unarmed target: never shoots back, so the shooter's stream is
        // identical across sims with the same seed. Faced at the shooter
        // (tracker yaw -90deg) so frontal-arc checks read frontal.
        static int SpawnTarget(GameplaySim sim, float x, float z, int directArmor, float minRed, float maxRed)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = -1.5707963f;
            a.side = 1;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000000;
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
            return sim.Spawn(a);
        }

        static int Loss(GameplaySim sim, int id)
        {
            return 10000000 - sim.View.HP(id);
        }

        static void ScenarioBoxGeometry()
        {
            var shots = new[]
            {
                new DirectShot { ox = 0.9f, oy = 4f, oz = 1.9f, dy = -1f, maxDistance = 10f,
                    baseDamage = 10000, excludeIndex = -1 },
                new DirectShot { ox = 1.1f, oy = 4f, oz = 0f, dy = -1f, maxDistance = 10f,
                    baseDamage = 10000, excludeIndex = -1 },
                new DirectShot { ox = -6f, oy = 2f, oz = 2f, dx = 1f, maxDistance = 20f,
                    baseDamage = 10000, excludeIndex = -1 },
                new DirectShot { ox = -6f, oy = 2f, oz = 2.1f, dx = 1f, maxDistance = 20f,
                    baseDamage = 10000, excludeIndex = -1 },
                new DirectShot { ox = 9f, oy = 1f, oz = -6f, dz = 1f, maxDistance = 20f,
                    baseDamage = 10000, excludeIndex = -1 }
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
            var terrain = new SimTerrainAuthority.CenteredRange();
            DirectFire.Resolve(shots, shots.Length, bodies, bodies.Length,
                null, null, 0f, heights, null, ref grid, ref rng, hits, float.PositiveInfinity, occlusion: terrain);
            DirectFire.BuildGrid(bodies, bodies.Length, ref grid);
            DirectFire.ResolveGrid(shots, shots.Length, bodies, bodies.Length, null, null, 0f,
                heights, null, ref grid, ref gridRng, indexed, occlusion: terrain);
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
            var world = SimTerrainQueries.CreateFlatTerrainWorld(16, 8, 1234);
            var map = new SimTerrainQueries(world, 16, 8);
            // The ramp reaches the ray height at x=5 m.
            var ridge = new SurfacePatch(1, FeatureKind.Berm, 0, 0,
                SurfaceFlags.BlocksVision | SurfaceFlags.BlocksRays,
                400, 100, 700, 400, 100, new[] { 0, 0, 0, 0, 0, 200, 300, 0, 0, 200, 300, 0, 0, 0, 0, 0 });
            world.Step(Array.Empty<Sim.Protocol.Command>(), new[] { ridge }, out bool accepted);
            if (!accepted) throw new InvalidOperationException("Ridge rejected.");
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
            var paint = new MapData(16, 8);
            map = SimTerrainAuthority.Mirror(paint);
            ray.oy = 2f;
            Check("terrain edit clears the same ray",
                float.IsPositiveInfinity(map.FirstBlocker(ray, 12f)), "ridge lowered to datum");
            paint.SetCell(2, 2, TerrainType.Even, -3);
            map = SimTerrainAuthority.Mirror(paint);
            ray.oy = -1f;
            ray.dx = 0f;
            ray.dy = -1f;
            Check("vertical ray in depression reaches local ground",
                Math.Abs(map.FirstBlocker(ray, 10f) - 2f) < 0.0001f, "starts below datum with 2 m clearance");

            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            SpawnShooter(sim, 100.5f, 100.5f);
            int target = SpawnTarget(sim, 150.5f, 100.5f, 0, 0f, 0f);
            sim.Step(100);
            Check("live orders fire on flat ground",
                sim.firedTotal > 0 && Loss(sim, target) > 0, "seed 1234, shots damage the target");
            int loss = Loss(sim, target);
            int fired = sim.firedTotal;
            Check("ridge construction accepted", sim.Construct(RidgePatch()), "same units and order state");
            sim.Step(100);
            Check("live orders see terrain edit without rebuilding",
                sim.firedTotal > fired && Loss(sim, target) == loss, "shots continue, absorbed by the ridge");
        }

        // 3 m wide, 11 m long, 12 m tall ray-blocking ridge between the
        // shooter and the target lanes above. Edges match the flat datum so
        // the patch stitches; construction is add-only (D-068), so the
        // lowering half of the old check now needs a fresh world.
        static SurfacePatch RidgePatch()
        {
            const int left = 12400, bottom = 9500, right = 12700, top = 10600, spacing = 100;
            int cols = (right - left) / spacing + 1;
            int rows = (top - bottom) / spacing + 1;
            var heights = new int[cols * rows];
            for (int r = 1; r < rows - 1; r++)
                for (int c = 1; c < cols - 1; c++)
                    heights[r * cols + c] = 1200;
            return new SurfacePatch(1, FeatureKind.Berm, 0, 0,
                SurfaceFlags.BlocksRays | SurfaceFlags.BlocksVision,
                left, bottom, right, top, spacing, heights);
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static void Drive(GameplaySim sim, float seconds)
        {
            sim.Step((int)(seconds * 10f));
        }

        static void ScenarioFlatSubtracts()
        {
            Console.WriteLine("A: flat armor subtracts per hit");
            GameplaySim bare = GameplaySim.Flat(400, 400, 1234u, 64);
            bare.Spawn(ShooterArgs(100.5f, 100.5f, false));
            int t0 = bare.Spawn(TargetArgs(150.5f, 100.5f, 0, 0f, 0f));
            Drive(bare, 10f);
            GameplaySim armored = GameplaySim.Flat(400, 400, 1234u, 64);
            armored.Spawn(ShooterArgs(100.5f, 100.5f, false));
            int t3 = armored.Spawn(TargetArgs(150.5f, 100.5f, 3000, 0f, 0f));
            Drive(armored, 10f);
            Check("same shot count", bare.firedTotal == armored.firedTotal && bare.firedTotal > 0,
                bare.firedTotal + " vs " + armored.firedTotal);
            long saved = Loss(bare, t0) - Loss(armored, t3);
            long expect = 3000L * bare.firedTotal;
            Check("saves 3 per shot", Math.Abs(saved - expect) <= 50L,
                "saved=" + saved + " expect=" + expect);
        }

        static SpawnArgs ShooterArgs(float x, float z, bool useDispersion)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = 1.5707963f;
            a.side = 0;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000000;
            a.radius = 0.5f;
            a.topY = 2f;
            a.topSpeed = 1.67f;
            a.rotRadS = 2.0943951f;
            a.turnRadius = 0f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.armorDirect = 0;
            a.armorBlast = 0;
            a.slots = new[] { ShooterSlot(useDispersion) };
            return a;
        }

        static SpawnArgs TargetArgs(float x, float z, int directArmor, float minRed, float maxRed)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = -1.5707963f;
            a.side = 1;
            a.domain = DirectFireDomain.Infantry;
            a.hp = 10000000;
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
            return a;
        }

        static void ScenarioChipFloor()
        {
            Console.WriteLine("B: armor past max roll stops all damage");
            GameplaySim sim = GameplaySim.Flat(400, 400, 1234u, 64);
            sim.Spawn(ShooterArgs(100.5f, 100.5f, true));
            int t = sim.Spawn(TargetArgs(150.5f, 100.5f, 100000, 0f, 0f));
            Drive(sim, 10f);
            Check("fired", sim.firedTotal > 0, sim.firedTotal + " shots");
            Check("every hit deals zero", Loss(sim, t) == 0L && sim.firedTotal > 0,
                "loss=" + Loss(sim, t));
        }

        static void ScenarioFrontalStacks()
        {
            Console.WriteLine("C: tank frontal rolls on top of flat, front arc only");
            GameplaySim flat = GameplaySim.Flat(400, 400, 1234u, 64);
            flat.Spawn(ShooterArgs(100.5f, 100.5f, true));
            int tf = flat.Spawn(TargetArgs(150.5f, 100.5f, 2000, 0f, 0f));
            Drive(flat, 10f);
            GameplaySim tank = GameplaySim.Flat(400, 400, 1234u, 64);
            tank.Spawn(ShooterArgs(100.5f, 100.5f, true));
            int tt = tank.Spawn(TargetArgs(150.5f, 100.5f, 2000, 0.5f, 0.9f));
            Drive(tank, 10f);
            Check("same shot count", flat.firedTotal == tank.firedTotal && flat.firedTotal > 0,
                flat.firedTotal + " vs " + tank.firedTotal);
            Check("frontal takes less", Loss(tank, tt) < Loss(flat, tf),
                "tank=" + Loss(tank, tt).ToString("F2") + " flat=" + Loss(flat, tf).ToString("F2"));
            Check("frontal can still take damage", Loss(tank, tt) > 0f,
                "tank=" + Loss(tank, tt).ToString("F2"));
        }
    }
}
