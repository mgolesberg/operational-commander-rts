using System;
using System.Collections.Generic;

namespace OCP
{
    // Headless parity between the dense MapData raster and the spec-02
    // store (coarse tiled base + sparse per-cell features) behind
    // ITerrainQueries: same heights, passability, speed profiles, costs,
    // segment walks, rays, coarse flow fields and OrderBook steering on
    // both. C# 5 only so the CodeDom gate compiles it.
    internal sealed class TerrainSim
    {
        public ITerrainQueries terrain;
        public UnitTracker tracker;
        public FlowField flow;
        public OrderBook book;
        public float clock;

        public TerrainSim(ITerrainQueries terrain)
        {
            this.terrain = terrain;
            int w = terrain.Width;
            int cells = (w + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (w + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, terrain, tracker, flow, 1234u, null);
            clock = 0f;
        }

        public void Tick(float dt)
        {
            clock += dt;
            book.Tick(dt, clock);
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
            a.slots = new SlotArgs[0];
            book.Spawn(id, a);
            return id;
        }
    }

    public static class TerrainVerify
    {
        const float Dt = 1f / 30f;
        static int failures;

        static void Check(string name, bool pass, string detail)
        {
            if (pass)
            {
                Console.WriteLine("  [PASS] " + name + " -- " + detail);
            }
            else
            {
                Console.WriteLine("  [FAIL] " + name + " -- " + detail);
                failures++;
            }
        }

        static int mismatches;
        static string firstMismatch;

        static void CompareCell(ITerrainQueries a, ITerrainQueries b, int x, int z, string tag)
        {
            if (a.HeightAt(x, z) != b.HeightAt(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " HeightAt(" + x + "," + z + ") " + a.HeightAt(x, z) + " vs " + b.HeightAt(x, z);
                return;
            }
            if (a.IsPassable(x, z) != b.IsPassable(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " IsPassable(" + x + "," + z + ")";
                return;
            }
            if (a.SpeedProfileAt(x, z) != b.SpeedProfileAt(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " SpeedProfileAt(" + x + "," + z + ") " + a.SpeedProfileAt(x, z) + " vs " + b.SpeedProfileAt(x, z);
                return;
            }
            if (a.MoveCostAt(x, z) != b.MoveCostAt(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " MoveCostAt(" + x + "," + z + ")";
            }
            if (a.TerrainAt(x, z) != b.TerrainAt(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " TerrainAt(" + x + "," + z + ")";
            }
            if (a.VegAt(x, z) != b.VegAt(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " VegAt(" + x + "," + z + ")";
            }
            if (a.IsRough(x, z) != b.IsRough(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " IsRough(" + x + "," + z + ")";
            }
            if (a.HasTracks(x, z) != b.HasTracks(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " HasTracks(" + x + "," + z + ")";
            }
            if (a.HasSharpSurface(x, z) != b.HasSharpSurface(x, z))
            {
                mismatches++;
                if (firstMismatch == null)
                    firstMismatch = tag + " HasSharpSurface(" + x + "," + z + ")";
            }
        }

        static void CompareAllCells(ITerrainQueries a, ITerrainQueries b, int w, int h, string tag)
        {
            mismatches = 0;
            firstMismatch = null;
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                    CompareCell(a, b, x, z, tag);
            }
        }

        static void ScenarioFlat()
        {
            Console.WriteLine("A: flat map parity, 400x400 all cells");
            var raster = new MapData(400, 400);
            raster.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            var store = new CompositeTerrain(400, 400);
            store.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            CompareAllCells(raster, store, 400, 400, "flat");
            Check("flat per-cell queries match", mismatches == 0, mismatches + " mismatches" + (firstMismatch == null ? "" : ", first: " + firstMismatch));
            Check("MaxElevation matches", raster.MaxElevation == store.MaxElevation, "raster=" + raster.MaxElevation + " store=" + store.MaxElevation);
            Check("empty ground stores nothing", store.FeatureCount == 0, "features=" + store.FeatureCount);
            Check("revision stays zero while empty", store.Revision == 0, "rev=" + store.Revision);
        }

        static void ScenarioTrench()
        {
            Console.WriteLine("B: trench parity, 700x700 + TrenchLine(250,300,450,300,openSouth)");
            var raster = new MapData(700, 700);
            raster.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            raster.TrenchLine(250f, 300f, 450f, 300f, true);
            var store = new CompositeTerrain(700, 700);
            store.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            store.TrenchLine(250f, 300f, 450f, 300f, true);
            CompareAllCells(raster, store, 700, 700, "trench");
            Check("trench per-cell queries match", mismatches == 0, mismatches + " mismatches" + (firstMismatch == null ? "" : ", first: " + firstMismatch));
            Check("MaxElevation matches", raster.MaxElevation == store.MaxElevation, "raster=" + raster.MaxElevation + " store=" + store.MaxElevation);
            Console.WriteLine("  [info] trench features=" + store.FeatureCount + " revision=" + store.Revision);
            Check("trench stays sparse", store.FeatureCount > 0 && store.FeatureCount < 5000, "features=" + store.FeatureCount);
        }

        static void PaintMixed(MapData raster, CompositeTerrain store)
        {
            raster.FillRect(0, 0, 63, 63, TerrainType.Open, 0);
            store.FillRect(0, 0, 63, 63, TerrainType.Open, 0);
            raster.FillRect(15, 16, 15, 24, TerrainType.Even, 3);
            store.FillRect(15, 16, 15, 24, TerrainType.Even, 3);
            raster.FillRect(30, 30, 38, 34, TerrainType.Water1m, 0);
            store.FillRect(30, 30, 38, 34, TerrainType.Water1m, 0);
            raster.SetCell(40, 40, TerrainType.WaterDeep, 0);
            store.SetCell(40, 40, TerrainType.WaterDeep, 0);
            for (int z = 10; z <= 14; z++)
            {
                raster.SetOverlays(10, z, false, VegLevel.Light, false);
                store.SetOverlays(10, z, false, VegLevel.Light, false);
                raster.SetOverlays(12, z, true, VegLevel.Thick, true);
                store.SetOverlays(12, z, true, VegLevel.Thick, true);
            }
            raster.AddHull(20.5f, 25.5f, 1f);
            store.AddHull(20.5f, 25.5f, 1f);
            raster.MarkSharpSurface(15, 16, 15, 24);
            store.MarkSharpSurface(15, 16, 15, 24);
        }

        static void ScenarioMixed()
        {
            Console.WriteLine("C: wall/water/veg/berm parity, 64x64 all cells");
            var raster = new MapData(64, 64);
            var store = new CompositeTerrain(64, 64);
            PaintMixed(raster, store);
            CompareAllCells(raster, store, 64, 64, "mixed");
            Check("mixed per-cell queries match", mismatches == 0, mismatches + " mismatches" + (firstMismatch == null ? "" : ", first: " + firstMismatch));
            Check("MaxElevation matches", raster.MaxElevation == store.MaxElevation, "raster=" + raster.MaxElevation + " store=" + store.MaxElevation);
            Console.WriteLine("  [info] mixed features=" + store.FeatureCount + " revision=" + store.Revision);
        }

        static void CheckTraverse(ITerrainQueries a, ITerrainQueries b, float x0, float z0, float x1, float z1, string name)
        {
            bool ea = a.CanTraverse(x0, z0, x1, z1);
            bool eb = b.CanTraverse(x0, z0, x1, z1);
            Check("traverse " + name, ea == eb, "(" + x0 + "," + z0 + ")->(" + x1 + "," + z1 + ") raster=" + ea + " store=" + eb);
        }

        static void ScenarioSegments()
        {
            Console.WriteLine("D: segment + ray batteries on trench map");
            var raster = new MapData(700, 700);
            raster.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            raster.TrenchLine(250f, 300f, 450f, 300f, true);
            var store = new CompositeTerrain(700, 700);
            store.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            store.TrenchLine(250f, 300f, 450f, 300f, true);
            CheckTraverse(raster, store, 100.5f, 100.5f, 600.5f, 600.5f, "open diagonal");
            CheckTraverse(raster, store, 100.5f, 300.5f, 600.5f, 300.5f, "along trench");
            CheckTraverse(raster, store, 350.5f, 100.5f, 350.5f, 500.5f, "across trench");
            CheckTraverse(raster, store, 100.5f, 100.5f, 900.5f, 100.5f, "past east edge");
            CheckTraverse(raster, store, -50.5f, 100.5f, 100.5f, 100.5f, "from outside west");
            CheckTraverse(raster, store, 200.5f, 200.5f, 200.5f, 200.5f, "zero length open");
            CheckTraverse(raster, store, 250.5f, 299.5f, 251.5f, 300.5f, "trench corner step");
            var mixedR = new MapData(64, 64);
            var mixedS = new CompositeTerrain(64, 64);
            PaintMixed(mixedR, mixedS);
            CheckTraverse(mixedR, mixedS, 5.5f, 32.5f, 50.5f, 32.5f, "over water lane");
            CheckTraverse(mixedR, mixedS, 35.5f, 35.5f, 45.5f, 45.5f, "into deep water");
            CheckTraverse(mixedR, mixedS, 14.5f, 20.5f, 16.5f, 20.5f, "through wall cell");
            CheckRay(raster, store, 100f, 5f, 100f, 1f, 0f, 0f, 400f, "flat miss");
            CheckRay(raster, store, 350f, 5f, 295f, 0f, -1f, 0f, 30f, "down into trench");
            CheckRay(raster, store, 100f, 2.5f, 100f, 1f, 0f, 0f, 400f, "grazing over flat");
            CheckRay(mixedR, mixedS, 10f, 5f, 20f, 0f, -1f, 0f, 30f, "down onto wall");
            CheckRay(mixedR, mixedS, 10f, 1f, 10f, 0f, 1f, 0f, 30f, "void ray up");
            CheckRay(mixedR, mixedS, 10f, 1f, 10f, 1f, 0f, 0f, 0f, "zero maxDist");
            CheckRay(mixedR, mixedS, -100f, 1f, 10f, 1f, 0f, 0f, 50f, "starts out of map");
        }

        static void CheckRay(ITerrainQueries a, ITerrainQueries b, float ox, float oy, float oz, float dx, float dy, float dz, float maxDist, string name)
        {
            float ha;
            float hb;
            bool ea = a.RayTerrain(ox, oy, oz, dx, dy, dz, maxDist, out ha);
            bool eb = b.RayTerrain(ox, oy, oz, dx, dy, dz, maxDist, out hb);
            bool same = ea == eb && (!ea || ha == hb);
            Check("ray " + name, same, "raster=(" + ea + "," + ha + ") store=(" + eb + "," + hb + ")");
        }

        static DirectShot Ray(float ox, float oy, float oz, float dx, float dy, float dz)
        {
            var shot = new DirectShot();
            shot.ox = ox;
            shot.oy = oy;
            shot.oz = oz;
            shot.dx = dx;
            shot.dy = dy;
            shot.dz = dz;
            return shot;
        }

        static void CheckBlocker(IShotOcclusion a, IShotOcclusion b, DirectShot shot, float limit, string name)
        {
            float ha = a.FirstBlocker(shot, limit);
            float hb = b.FirstBlocker(shot, limit);
            bool same = (float.IsPositiveInfinity(ha) && float.IsPositiveInfinity(hb)) || ha == hb;
            Check("blocker " + name, same, "raster=" + ha + " store=" + hb);
        }

        static void CheckObstruction(IExplosionTerrain a, IExplosionTerrain b,
            float x0, float y0, float z0, float x1, float y1, float z1, float limit, string name)
        {
            float oa = a.TerrainObstruction(x0, y0, z0, x1, y1, z1, limit);
            float ob = b.TerrainObstruction(x0, y0, z0, x1, y1, z1, limit);
            Check("obstruction " + name, oa == ob, "raster=" + oa + " store=" + ob);
        }

        static void CheckSight(ITerrainQueries a, ITerrainQueries b,
            float ox, float oy, float oz, float tx, float ty, float tz, string name)
        {
            bool va = Vision.HasLineOfSight(a, ox, oy, oz, tx, ty, tz);
            bool vb = Vision.HasLineOfSight(b, ox, oy, oz, tx, ty, tz);
            Check("sight " + name, va == vb, "raster=" + va + " store=" + vb);
        }

        static void ScenarioOcclusion()
        {
            Console.WriteLine("I: shot occlusion, blast exposure and sight parity");
            var raster = new MapData(700, 700);
            raster.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            raster.TrenchLine(250f, 300f, 450f, 300f, true);
            var store = new CompositeTerrain(700, 700);
            store.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            store.TrenchLine(250f, 300f, 450f, 300f, true);
            CheckBlocker(raster, store, Ray(100f, 5f, 100f, 1f, 0f, 0f), 400f, "flat miss");
            CheckBlocker(raster, store, Ray(350f, 5f, 295f, 0f, -1f, 0f), 30f, "down into trench");
            CheckBlocker(raster, store, Ray(100f, 0.5f, 300f, 1f, 0f, 0f), 400f, "graze along trench");
            CheckBlocker(raster, store, Ray(350f, -1f, 300f, 1f, 0f, 0f), 50f, "buried start");
            CheckBlocker(raster, store, Ray(100f, 5f, 100f, 0f, -1f, 0f), 30f, "vertical down");
            CheckBlocker(raster, store, Ray(100f, 0f, 100f, 0f, 1f, 0f), 30f, "vertical up");
            CheckBlocker(raster, store, Ray(100f, 5f, 100f, 1f, 0f, 0f), 0f, "zero limit");
            CheckBlocker(raster, store, Ray(-100f, 0.5f, 100f, 1f, 0f, 0f), 50f, "starts out of map");
            CheckBlocker(raster, store, Ray(100f, 1f, 100f, 0f, 0f, 0f), 10f, "zero direction");
            CheckSight(raster, store, 100f, 1.6f, 100f, 600f, 1.6f, 600f, "open diagonal");
            CheckSight(raster, store, 350f, 1.6f, 290f, 350f, 1.6f, 310f, "across trench");
            CheckSight(raster, store, 100f, 1.6f, 100f, 100f, 2.6f, 100f, "same column");
            CheckSight(raster, store, -50f, 1.6f, 100f, 100f, 1.6f, 100f, "starts outside");
            CheckSight(raster, store, 350f, -1f, 300f, 360f, 1f, 300f, "buried eye");

            var wallR = new MapData(64, 64);
            wallR.FillRect(0, 0, 63, 63, TerrainType.Open, 0);
            wallR.FillRect(30, 20, 33, 43, TerrainType.Even, 6);
            var wallS = new CompositeTerrain(64, 64);
            wallS.FillRect(0, 0, 63, 63, TerrainType.Open, 0);
            wallS.FillRect(30, 20, 33, 43, TerrainType.Even, 6);
            CheckBlocker(wallR, wallS, Ray(10f, 1f, 32f, 1f, 0f, 0f), 60f, "wall blocks");
            CheckBlocker(wallR, wallS, Ray(10f, 7f, 32f, 1f, 0f, 0f), 60f, "over the wall");
            CheckBlocker(wallR, wallS, Ray(10f, 6f, 32f, 1f, 0f, 0f), 60f, "tangent at wall top");
            CheckBlocker(wallR, wallS, Ray(30f, 1f, 32f, 0f, 0f, 0f), 10f, "buried zero direction");
            CheckBlocker(wallR, wallS, Ray(30f, 1f, 32f, 0f, -1f, 0f), 10f, "buried vertical");
            CheckObstruction(wallR, wallS, 5f, 1f, 5f, 50f, 1f, 50f, 10f, "open flat");
            CheckObstruction(wallR, wallS, 10f, 1f, 32f, 50f, 1f, 32f, 10f, "through wall");
            CheckObstruction(wallR, wallS, 10f, 1f, 32f, 50f, 1f, 32f, 1f, "capped by limit");
            CheckObstruction(wallR, wallS, 10f, 7f, 32f, 50f, 7f, 32f, 10f, "over the wall");
            CheckObstruction(wallR, wallS, 10f, 9f, 32f, 50f, 9f, 32f, 10f, "sky line");
            CheckSight(wallR, wallS, 10f, 1.6f, 32f, 50f, 1.6f, 32f, "wall blocks sight");
            CheckSight(wallR, wallS, 10f, 1.6f, 10f, 50f, 1.6f, 10f, "sight past the wall");
        }

        static void ScenarioFlowField()
        {
            Console.WriteLine("E: FlowField parity on trench map");
            var raster = new MapData(700, 700);
            raster.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            raster.TrenchLine(250f, 300f, 450f, 300f, true);
            var store = new CompositeTerrain(700, 700);
            store.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            store.TrenchLine(250f, 300f, 450f, 300f, true);
            int coarse = (700 + 9) / 10;
            var flowR = new FlowField(0f, 0f, 10f, coarse, coarse);
            var flowS = new FlowField(0f, 0f, 10f, coarse, coarse);
            flowR.BuildCoarse(raster);
            flowS.BuildCoarse(store);
            flowR.ComputeGoal(660f, 660f);
            flowS.ComputeGoal(660f, 660f);
            int bad = 0;
            string first = null;
            for (int gz = 0; gz < coarse; gz++)
            {
                for (int gx = 0; gx < coarse; gx++)
                {
                    float dxr;
                    float dzr;
                    float dxs;
                    float dzs;
                    flowR.SampleDir(gx * 10f + 5f, gz * 10f + 5f, out dxr, out dzr);
                    flowS.SampleDir(gx * 10f + 5f, gz * 10f + 5f, out dxs, out dzs);
                    if (dxr != dxs || dzr != dzs)
                    {
                        bad++;
                        if (first == null)
                            first = "cell(" + gx + "," + gz + ") raster=(" + dxr + "," + dzr + ") store=(" + dxs + "," + dzs + ")";
                    }
                }
            }
            Check("flow directions match", bad == 0, bad + " mismatches" + (first == null ? "" : ", first: " + first));
        }

        static int SpawnFoot(TerrainSim sim, float x, float z, int side)
        {
            int id = sim.tracker.Add(x, z, 0f, 0.5f);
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
            a.slots = new SlotArgs[0];
            sim.book.Spawn(id, a);
            return id;
        }

        static void RunBook(TerrainSim sim, int hiderA, int hiderB, int sitter, int mover)
        {
            sim.book.SetHide(hiderA);
            sim.book.SetHide(hiderB);
            sim.book.SetIdle(sitter);
            sim.book.SetMove(mover, 500f, 450f);
            for (int t = 0; t < 600; t++)
                sim.Tick(1f / 30f);
        }

        static string PoseString(TerrainSim sim, int id)
        {
            TrackedUnit u;
            sim.tracker.TryGet(id, out u);
            return u.x.ToString("F4") + "," + u.z.ToString("F4") + "," + sim.book.BaseY(id).ToString("F4") + "," + (sim.book.IsKneeling(id) ? "K" : "S");
        }

        static void ScenarioOrderBook()
        {
            Console.WriteLine("F: OrderBook steering parity on trench map, 600 ticks");
            var raster = new MapData(700, 700);
            raster.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            raster.TrenchLine(250f, 300f, 450f, 300f, true);
            var store = new CompositeTerrain(700, 700);
            store.FillRect(0, 0, 699, 699, TerrainType.Open, 0);
            store.TrenchLine(250f, 300f, 450f, 300f, true);
            var simR = new TerrainSim(raster);
            var simS = new TerrainSim(store);
            int rHiderA = SpawnFoot(simR, 340f, 292f, 0);
            int rHiderB = SpawnFoot(simR, 355f, 310f, 0);
            int rSitter = SpawnFoot(simR, 300f, 296f, 0);
            int rMover = SpawnFoot(simR, 100f, 300f, 0);
            int sHiderA = SpawnFoot(simS, 340f, 292f, 0);
            int sHiderB = SpawnFoot(simS, 355f, 310f, 0);
            int sSitter = SpawnFoot(simS, 300f, 296f, 0);
            int sMover = SpawnFoot(simS, 100f, 300f, 0);
            RunBook(simR, rHiderA, rHiderB, rSitter, rMover);
            RunBook(simS, sHiderA, sHiderB, sSitter, sMover);
            Check("hider A matches", PoseString(simR, rHiderA) == PoseString(simS, sHiderA), "raster=" + PoseString(simR, rHiderA) + " store=" + PoseString(simS, sHiderA));
            Check("hider B matches", PoseString(simR, rHiderB) == PoseString(simS, sHiderB), "raster=" + PoseString(simR, rHiderB) + " store=" + PoseString(simS, sHiderB));
            Check("sitter matches", PoseString(simR, rSitter) == PoseString(simS, sSitter), "raster=" + PoseString(simR, rSitter) + " store=" + PoseString(simS, sSitter));
            Check("mover matches", PoseString(simR, rMover) == PoseString(simS, sMover), "raster=" + PoseString(simR, rMover) + " store=" + PoseString(simS, sMover));
            Check("no shots fired either side", simR.book.FiredShots.Count == 0 && simS.book.FiredShots.Count == 0, "raster=" + simR.book.FiredShots.Count + " store=" + simS.book.FiredShots.Count);
        }

        static void ScenarioInterp()
        {
            Console.WriteLine("G: fixed-diagonal interpolation unit check");
            var store = new CompositeTerrain(700, 700);
            store.Base.SetSample(40, 40, 10);
            Check("plateau height", store.Base.HeightCm(20250, 20250) == 50, "got " + store.Base.HeightCm(20250, 20250));
            Check("off-plateau height", store.Base.HeightCm(20100, 20300) == 40, "got " + store.Base.HeightCm(20100, 20300));
            Check("cell rounds to meters", store.HeightAt(202, 202) == 1, "got " + store.HeightAt(202, 202));
            Check("near-flat cell rounds to zero", store.HeightAt(201, 203) == 0, "got " + store.HeightAt(201, 203));
            Check("base max tracks paint", store.Base.MaximumElevationCm == 100, "got " + store.Base.MaximumElevationCm);
        }

        static void ScenarioLarge()
        {
            Console.WriteLine("H: 10km smoke test, trench + wall on flat base");
            var store = new CompositeTerrain(10000, 10000);
            store.TrenchLine(4500f, 4500f, 4600f, 4500f, true);
            store.FillRect(100, 100, 100, 120, TerrainType.Even, 2);
            int found = 0;
            for (int z = 4490; z < 4510; z++)
            {
                for (int x = 4490; x < 4610; x++)
                {
                    if (store.HeightAt(x, z) == -3)
                        found++;
                }
            }
            Check("trench floor present", found > 0, "cut cells=" + found);
            Check("far field stays datum", store.HeightAt(10, 10) == 0 && store.HeightAt(9999, 9999) == 0, "ok");
            Check("wall raises MaxElevation", store.MaxElevation == 2, "max=" + store.MaxElevation);
            Console.WriteLine("  [info] base samples=" + store.Base.SampleCount + " (dense raster would carry 100M height+ground values)");
            Console.WriteLine("  [info] trench+wall features=" + store.FeatureCount);
            Check("sparse stays sparse", store.FeatureCount > 0 && store.FeatureCount < 5000, "features=" + store.FeatureCount);
        }

        public static int Run()
        {
            failures = 0;
            ScenarioFlat();
            ScenarioTrench();
            ScenarioMixed();
            ScenarioSegments();
            ScenarioOcclusion();
            ScenarioFlowField();
            ScenarioOrderBook();
            ScenarioInterp();
            ScenarioLarge();
            if (failures == 0)
                Console.WriteLine("TERRAIN OK");
            return failures;
        }
    }
}
