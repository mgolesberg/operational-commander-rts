using System;
using System.Collections.Generic;

// Headless order-queue + hold-fire checks (F-001). Same CodeDom pattern
// as Tools/TrenchRat: pure-C# sim sources, no Unity. C# 5 only.
// Scenarios: queued legs run in order, shift-from-idle issues at once,
// Stop clears the queue, hold-fire faces the enemy without moving or
// firing. (Full seven-order coverage belongs to F-006.)
namespace OCP
{
    internal sealed class CommandSim
    {
        public MapData map;
        public UnitTracker tracker;
        public FlowField flow;
        public OrderBook book;
        public float clock;
        public int firedTotal;

        public static MapData CreateDefaultMap()
        {
            var map = new MapData(400, 400);
            map.FillRect(0, 0, 399, 399, TerrainType.Open, 0);
            return map;
        }

        public CommandSim(IDirectRayResolver directRays = null)
            : this(CreateDefaultMap(), directRays)
        {
        }

        public CommandSim(MapData map, IDirectRayResolver directRays)
        {
            this.map = map;
            int cells = (400 + 7) / 8;
            tracker = new UnitTracker(64, 0f, 0f, 8f, cells, cells);
            int coarse = (400 + 9) / 10;
            flow = new FlowField(0f, 0f, 10f, coarse, coarse);
            book = new OrderBook(64, map, tracker, flow, 1234u, null, directRays: directRays);
            clock = 0f;
            firedTotal = 0;
        }

        public void Tick(float dt)
        {
            clock += dt;
            book.Tick(dt, clock);
            firedTotal += book.FiredShots.Count;
        }

        public int SpawnInf(float x, float z, int side, int weaponId = 0, int resistedWeaponId = 0,
            float damage = 8.33f)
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
            a.resistedWeaponId = resistedWeaponId;
            a.damageReduction = 1f;
            SlotArgs[] slots = new SlotArgs[1];
            var sl = new SlotArgs();
            sl.weaponId = weaponId;
            sl.damage = damage;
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

        public int SpawnTank(float x, float z, int side, SlotArgs[] slots = null, int inside = 0, int outside = 0, int directArmor = 0)
        {
            int id = tracker.Add(x, z, 0f, 3f);
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Vehicle;
            a.hp = 200f;
            a.internalSpots = inside;
            a.armorDirect = directArmor;
            a.externalSpots = outside;
            a.radius = 3f;
            a.topY = 3f;
            a.topSpeed = 8f;
            a.rotRadS = 1f;
            a.turnRadius = 8f;
            a.armorMin = 0f;
            a.armorMax = 0f;
            a.slots = slots ?? new SlotArgs[0];
            book.Spawn(id, a);
            return id;
        }
    }

    public static class UnitCommandVerify
    {
        const float Dt = 1f / 30f;
        static int failures;
        static IDirectRayResolver simRays;

        public static int Run(string terrainCsv, IDirectRayResolver directRays = null)
        {
            simRays = directRays;
            failures = 0;
            ScenarioQueuedLegsRunInOrder();
            ScenarioQueueFromIdleIssuesAtOnce();
            ScenarioStopClearsQueue();
            ScenarioHoldFire();
            ScenarioIndependentMounts();
            ScenarioTankCannonTraverse();
            ScenarioMountMovementPenalties();
            ScenarioWeaponProtection();
            ScenarioMortarMobility();
            ScenarioMortarBrowning();
            ScenarioLocomotionHeight();
            ScenarioTerrainSpeeds(terrainCsv);
            ScenarioAccelerationAndBraking(new TerrainSpeedTable(terrainCsv));
            ScenarioMoveArrival();
            ScenarioPriorityMove();
            ScenarioAttackMoveResume();
            ScenarioChaseTargetDeath();
            ScenarioAttackGroundOverride();
            ScenarioIdleAndHide();
            ScenarioHealthBars();
            ScenarioTransport();
            ScenarioTransportDirectFire();
            ScenarioTransportPenetration();
            simRays = null;
            Console.WriteLine(failures == 0 ? "UNITCOMMANDS OK" : "UNITCOMMANDS FAIL (" + failures + ")");
            return failures;
        }

        static void ScenarioTransport()
        {
            var sim = new CommandSim(simRays);
            var vehicle = sim.SpawnTank(100f, 100f, 0, inside: 1, outside: 1);
            var interior = sim.SpawnInf(87f, 100f, 0);
            var exterior = sim.SpawnInf(86f, 100f, 0);
            var overflow = sim.SpawnInf(85f, 100f, 0);
            var enemy = sim.SpawnTank(90f, 120f, 1, outside: 1);
            sim.book.SetHoldFire(enemy);
            Check("transport validates board orders",
                !sim.book.SetBoard(interior, enemy) && !sim.book.SetBoard(vehicle, enemy)
                && !sim.book.SetBoard(interior, -1), "enemy carrier, non-infantry and invalid target");
            sim.book.SetBoard(interior, vehicle);
            // Let the first passenger board from outside the boarding radius.
            for (var i = 0; i < 240; i++)
                sim.Tick(Dt);
            sim.book.SetBoard(exterior, vehicle);
            sim.book.SetBoard(overflow, vehicle);
            for (var i = 0; i < 300; i++)
                sim.Tick(Dt);
            Check("transport approaches, fills interior first and rejects overflow",
                sim.book.IsInside(interior) && sim.book.IsRiding(exterior) && !sim.book.IsInside(exterior)
                && !sim.book.IsRiding(overflow) && sim.book.GetOrder(overflow) == UnitOrder.Idle,
                "1 interior + 1 exterior, 3 infantry");

            sim.book.SetHoldFire(overflow);
            sim.firedTotal = 0;
            sim.book.SetAttackGround(interior, 125f, 110f);
            sim.book.SetAttackGround(exterior, 125f, 110f);
            sim.book.SetMove(vehicle, 125f, 100f);
            for (var i = 0; i < 180; i++)
                sim.Tick(Dt);
            TrackedUnit hull, inside, outside;
            sim.tracker.TryGet(vehicle, out hull);
            sim.tracker.TryGet(interior, out inside);
            sim.tracker.TryGet(exterior, out outside);
            Check("mounted riders follow the hull with no firing",
                hull.x > 115f && Math.Abs(inside.x - hull.x) < 0.01f
                && Math.Abs(outside.x - hull.x) <= 2.51f
                && Math.Abs(sim.book.BaseY(exterior) - sim.book.BaseY(vehicle) - 3f) < 0.01f
                && sim.firedTotal == 0, "180 ticks, 0 shots");
            sim.book.ApplyExplosionDamage(interior, 2f, sim.clock);
            var before = sim.book.HP(exterior);
            sim.book.ApplyExplosionDamage(exterior, 2f, sim.clock);
            Check("interior shields blast while exterior takes resolved damage",
                sim.book.HP(interior) == sim.book.MaxHP(interior) && sim.book.HP(exterior) == before - 2f,
                "2 HP resolved blast damage");
            Check("unload clears both seats and returns riders to the ground",
                sim.book.Unload(vehicle) && !sim.book.IsRiding(interior) && !sim.book.IsRiding(exterior)
                && sim.book.BaseY(exterior) == 0f && !sim.book.Unload(vehicle),
                "both seats released, second unload is a no-op");
            sim.book.SetBoard(interior, vehicle);
            for (var i = 0; i < 180; i++)
                sim.Tick(Dt);
            var reboarded = sim.book.IsInside(interior);
            sim.book.ApplyExplosionDamage(vehicle, 1000f, sim.clock);
            sim.Tick(Dt);
            Check("vehicle loss dismounts surviving riders",
                reboarded && !sim.book.IsAlive(vehicle) && sim.book.IsAlive(interior)
                && !sim.book.IsRiding(interior) && sim.book.HP(interior) == 7.5f,
                "10 HP rider loses 2.5 HP on emergency exit");
        }

        static void ScenarioTransportDirectFire()
        {
            var sim = new CommandSim(simRays);
            var vehicle = sim.SpawnTank(100f, 100f, 0, inside: 1, outside: 1);
            var interior = sim.SpawnInf(96f, 100f, 0);
            var exterior = sim.SpawnInf(104f, 100f, 0);
            sim.book.SetBoard(interior, vehicle);
            sim.book.SetBoard(exterior, vehicle);
            sim.Tick(Dt);
            var gun = new SlotArgs { damage = 30f, period = 1f, maxRange = 50f,
                traverseHalfRad = (float)Math.PI };
            var shooter = sim.SpawnTank(120f, 102.5f, 1, new[] { gun });
            sim.tracker.Move(shooter, 120f, 102.5f, -(float)Math.PI * 0.5f);
            sim.book.SetChase(shooter, interior);
            sim.Tick(Dt);
            Check("direct chase drops an interior target",
                sim.book.GetOrder(shooter) == UnitOrder.Idle && sim.firedTotal == 0,
                "one tick, no shot at the interior rider");
            sim.book.SetChase(shooter, exterior);
            sim.Tick(Dt);
            var aimedAtSeatedCenter = false;
            if (sim.firedTotal == 1)
            {
                var shot = sim.book.FiredShots[0];
                var aimY = shot.oy + shot.dy * (100f - shot.ox) / shot.dx;
                aimedAtSeatedCenter = Math.Abs(aimY - 3.5f) < 0.01f;
            }
            Check("direct fire aims at the center of the one-meter seated profile",
                aimedAtSeatedCenter, "3 m deck, expected aim height 3.5 m");
            Check("a single exterior rider hit damages both passenger and hull",
                sim.firedTotal == 1 && !sim.book.IsAlive(exterior)
                && sim.book.HP(vehicle) < sim.book.MaxHP(vehicle),
                "shots=" + sim.firedTotal + ", HP exterior / carrier / interior: "
                    + sim.book.HP(exterior) + " / " + sim.book.HP(vehicle) + " / " + sim.book.HP(interior));
        }

        static void ScenarioTransportPenetration()
        {
            const int samples = 256;
            for (var lane = 0; lane < 2; lane++)
            {
                var sim = new CommandSim(simRays);
                var hull = sim.SpawnTank(100f, 100f, 0, inside: 2, directArmor: lane == 0 ? 0 : 50);
                var first = sim.SpawnInf(96f, 100f, 0);
                var second = sim.SpawnInf(104f, 100f, 0);
                sim.book.SetBoard(first, hull);
                sim.book.SetBoard(second, hull);
                sim.Tick(Dt);
                var gun = new SlotArgs { damage = 16f, period = Dt / 2f, maxRange = 50f };
                var shooter = sim.SpawnTank(120f, 100f, 1, new[] { gun });
                sim.tracker.Move(shooter, 120f, 100f, -(float)Math.PI * 0.5f);
                sim.book.SetChase(shooter, hull);
                var firstHits = 0;
                var secondHits = 0;
                var transferMatches = true;
                for (var i = 0; i < samples; i++)
                {
                    sim.book.SetHP(hull, 200f);
                    sim.book.SetHP(first, 10f);
                    sim.book.SetHP(second, 10f);
                    sim.Tick(Dt);
                    var firstLoss = 10f - sim.book.HP(first);
                    var secondLoss = 10f - sim.book.HP(second);
                    if (firstLoss > 0f)
                        firstHits++;
                    if (secondLoss > 0f)
                        secondHits++;
                    if (firstLoss + secondLoss > 0f)
                        transferMatches &= (firstLoss == 0f || secondLoss == 0f)
                            && Math.Abs(firstLoss + secondLoss - (200f - sim.book.HP(hull)) * 0.25f) < 0.001f;
                }
                var total = firstHits + secondHits;
                Check(lane == 0 ? "penetrations roll once and can select either interior seat"
                    : "nonpenetrating chip damage cannot hit occupants",
                    sim.firedTotal == samples && transferMatches
                    && (lane == 0 ? total >= 40 && total <= 90 && firstHits > 0 && secondHits > 0 : total == 0),
                    samples + " shots, rider hits " + firstHits + " / " + secondHits);
            }
        }

        static void ScenarioHealthBars()
        {
            var modes = new[] { HealthBarMode.InjuredAndHover, HealthBarMode.Always, HealthBarMode.SelectedAndHover };
            var visibleCases = new[] { 0xFE, 0xFF, 0xFC };
            var match = true;
            for (var i = 0; i < modes.Length; i++)
            {
                for (var flags = 0; flags < 8; flags++)
                {
                    var visible = HealthBars.Visible(modes[i], (flags & 1) != 0,
                        (flags & 2) != 0, (flags & 4) != 0);
                    match &= visible == ((visibleCases[i] & (1 << flags)) != 0);
                }
            }
            Check("all health bar modes show selected units", match, "24 visibility cases");
            Check("health fills clamp at both ends and handle zero maximum",
                HealthBars.Fraction(-2f, 10f) == 0f && HealthBars.Fraction(12f, 10f) == 1f
                    && HealthBars.Fraction(1f, 0f) == 0f && HealthBars.Fraction(5f, 10f) == 0.5f,
                "four fill cases");
            Check("health colors change at the quarter and half thresholds",
                HealthBars.ColorIndex(0.25f) == 0 && HealthBars.ColorIndex(0.26f) == 1
                    && HealthBars.ColorIndex(0.50f) == 1 && HealthBars.ColorIndex(0.51f) == 2,
                "four threshold cases");
        }

        static SlotArgs[] OrderTestWeapon()
        {
            return new[] { new SlotArgs
            {
                damage = 1f, period = 0.1f, maxRange = 50f,
                traverseHalfRad = MathF.PI, traverseRadS = 1000f
            } };
        }

        static TrackedUnit Pose(CommandSim sim, int id)
        {
            TrackedUnit unit;
            if (!sim.tracker.TryGet(id, out unit))
                throw new InvalidOperationException("Expected unit " + id + " in the tracker");
            return unit;
        }

        static void ScenarioLocomotionHeight()
        {
            var classes = new[]
            {
                LocomotionClass.Leg, LocomotionClass.Track, LocomotionClass.Wheeled,
                LocomotionClass.Walker, LocomotionClass.Hover, LocomotionClass.Unspecified,
                LocomotionClass.Unspecified
            };
            for (var i = 0; i < classes.Length; i++)
            {
                var sim = new CommandSim(simRays);
                // Deliberately cross locomotion and combat domain to catch a domain-based branch.
                var domain = i == 0 || i == 6 ? DirectFireDomain.Vehicle : DirectFireDomain.Infantry;
                var id = sim.tracker.Add(50.5f, 50.5f, 0f, 0.5f);
                sim.book.Spawn(id, new SpawnArgs
                {
                    x = 50.5f, z = 50.5f, hp = 10f, radius = 0.5f, topY = 2f,
                    domain = domain, locomotion = classes[i]
                });
                sim.map.FillRect(48, 48, 52, 52, TerrainType.Open, 3);
                sim.Tick(Dt);
                var expected = i == 0 || i == 5 ? Dt : 3f;
                var actual = sim.book.BaseY(id);
                Check("height follows " + classes[i] + " locomotion (" + domain + ")",
                    Math.Abs(actual - expected) < 0.0001f, actual.ToString("F4") + "m");
            }
        }

        static void ScenarioTerrainSpeeds(string csv)
        {
            var table = new TerrainSpeedTable(csv);
            var rows = csv.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Console.WriteLine("Terrain speed matrix (measured fraction of flat-ground maximum)");
            Console.WriteLine("| Ground | Vegetation | Soil | Moisture | Leg | Track | Wheeled | Walker |");
            Console.WriteLine("| --- | --- | --- | --- | ---: | ---: | ---: | ---: |");
            var wetRows = new List<string>();
            var cells = 0;
            var maxError = 0f;
            for (var r = 1; r < rows.Length; r++)
            {
                var row = rows[r].Split(',');
                var ground = (TerrainType)Enum.Parse(typeof(TerrainType), row[0]);
                var vegetation = row[1] == "VegLight" ? VegLevel.Light
                    : row[1] == "VegThick" ? VegLevel.Thick : VegLevel.None;
                var map = new MapData(30, 30);
                for (var z = 0; z < 30; z++)
                {
                    for (var x = 0; x < 30; x++)
                    {
                        map.SetCell(x, z, ground, 0, row[2] == "Soft", row[3] == "Wet");
                        map.SetOverlays(x, z, ground == TerrainType.Rough, vegetation, false);
                    }
                }
                var values = new string[5];
                for (var c = 0; c < values.Length; c++)
                {
                    const float startX = 5.5f;
                    const float topSpeed = 10f;
                    var tracker = new UnitTracker(1, 0f, 0f, 10f, 3, 3);
                    var flow = new FlowField(0f, 0f, 10f, 3, 3);
                    var book = new OrderBook(1, map, tracker, flow, 1234u, null, table);
                    var id = SpawnTerrainProbe(book, tracker, (LocomotionClass)(c + 1), startX, 5.5f, topSpeed);
                    book.SetMove(id, 13.5f, 5.5f);
                    book.Tick(Dt, Dt);
                    TrackedUnit pose;
                    tracker.TryGet(id, out pose);
                    var measured = (pose.x - startX) / (topSpeed * Dt);
                    values[c] = measured.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                    var expected = float.Parse(row[4 + c], System.Globalization.CultureInfo.InvariantCulture);
                    maxError = Math.Max(maxError, Math.Abs(measured - expected));
                    cells++;
                }
                var line = "| " + string.Join(" | ", row, 0, 4) + " | " + string.Join(" | ", values, 0, 4) + " |";
                if (row[3] == "Wet")
                    wetRows.Add(line);
                else
                    Console.WriteLine(line);
            }
            foreach (var line in wetRows)
                Console.WriteLine(line);
            Console.WriteLine("Hover speed: 70% in VegDense (VegThick), 100% on other passable terrain.");
            Check("all 155 locomotion and terrain pairs match authored speed factors",
                cells == 155 && maxError < 0.0001f, "max error " + maxError.ToString("G4"));

            var demoMap = new CompositeTerrain(200, 200);
            MapPresets.PaintDemo(demoMap);
            var demoTracker = new UnitTracker(2, 0f, 0f, 10f, 20, 20);
            var demo = new OrderBook(2, demoMap, demoTracker, new FlowField(0f, 0f, 10f, 20, 20),
                1234u, null, table);
            var arrival = new int[2];
            var factors = new[] { 1f, 0.64f };
            for (var lane = 0; lane < 2; lane++)
            {
                var z = MapPresets.SpeedLaneZ(lane);
                var yaw = MathF.PI / 2f;
                var id = demoTracker.Add(MapPresets.SpeedLaneStartX, z, yaw, 1f);
                demo.Spawn(id, new SpawnArgs
                {
                    x = MapPresets.SpeedLaneStartX, z = z, yaw = yaw, hp = 48f, radius = 1f, topY = 2f,
                    domain = DirectFireDomain.Vehicle, locomotion = LocomotionClass.Wheeled,
                    topSpeed = 34.7f, forwardAcceleration = 10f, braking = 70f,
                    turnRadius = 8f, rotRadS = MathF.PI / 3f
                });
                demo.SetMove(id, MapPresets.SpeedLaneEndX, z);
            }
            for (var tick = 1; tick <= 300; tick++)
            {
                demo.Tick(Dt, tick * Dt);
                for (var lane = 0; lane < 2; lane++)
                    if (arrival[lane] == 0 && demo.GetOrder(lane) == UnitOrder.Idle)
                        arrival[lane] = tick;
            }
            for (var lane = 0; lane < 2; lane++)
            {
                var cap = 34.7f * factors[lane];
                var distance = 60f - OrderBook.ArrivalM * 0.75f;
                var expected = distance / cap + cap / (2f * 10f * factors[lane]) + cap / (2f * 70f);
                Check(lane == 0 ? "road lane Move arrival" : "rough lane Move arrival",
                    arrival[lane] > 0 && Math.Abs(arrival[lane] * Dt - expected) <= 0.15f,
                    arrival[lane] + " ticks");
            }

            var barrierMap = new MapData(30, 30);
            var barrierTracker = new UnitTracker(1, 0f, 0f, 10f, 3, 3);
            barrierMap.FillRect(8, 0, 8, 29, TerrainType.WaterDeep, 0);
            var barrierBook = new OrderBook(1, barrierMap, barrierTracker,
                new FlowField(0f, 0f, 10f, 3, 3), 1234u, null, table);
            var probe = SpawnTerrainProbe(barrierBook, barrierTracker, LocomotionClass.Hover, 5.5f, 5.5f, 150f);
            barrierBook.SetMove(probe, 15.5f, 5.5f);
            barrierBook.Tick(Dt, Dt);
            TrackedUnit blocked;
            barrierTracker.TryGet(probe, out blocked);
            Check("a single large Move step cannot cross a one-cell deep-water barrier",
                blocked.x < 8f, "x=" + blocked.x.ToString("F2"));
            barrierMap.SetCell(8, 5, TerrainType.Water1m, 0);
            barrierBook.Tick(Dt, 2f * Dt);
            barrierTracker.TryGet(probe, out blocked);
            Check("shallow water admits the same Move step", blocked.x > 9f, "x=" + blocked.x.ToString("F2"));
        }

        static int SpawnTerrainProbe(OrderBook book, UnitTracker tracker, LocomotionClass locomotion,
            float x, float z, float topSpeed)
        {
            var yaw = MathF.PI / 2f;
            var id = tracker.Add(x, z, yaw, 0.5f);
            book.Spawn(id, new SpawnArgs
            {
                x = x, z = z, yaw = yaw, hp = 10f, radius = 0.5f, topY = 2f,
                locomotion = locomotion, topSpeed = topSpeed, rotRadS = 10f
            });
            return id;
        }

        static void ScenarioAccelerationAndBraking(TerrainSpeedTable terrainSpeeds)
        {
            var names = new[] { "Infantry sprint", "Pulsar Buggy", "Iron Curtain Tank", "Mortar carrier" };
            // The infantry probe starts its stop at the worst-case sprint speed.
            var caps = new[] { 5f, 34.7f, 16.67f, 17.78f };
            var rates = new[] { 1f, 10f, 1.11f, 2.25f };
            var brakes = new[] { 8f, 70f, 35f, 48f };
            var budgets = new[] { 1.58f, 8.62f, 4.25f, 5f };
            for (var i = 0; i < caps.Length; i++)
            {
                var sim = new CommandSim(simRays);
                var args = new SpawnArgs
                {
                    x = 30.5f, z = 50.5f, yaw = MathF.PI / 2f, hp = 10f, radius = 0.5f,
                    locomotion = i == 0 ? LocomotionClass.Leg : i == 1 ? LocomotionClass.Wheeled : LocomotionClass.Track,
                    topSpeed = caps[i], forwardAcceleration = rates[i], braking = brakes[i], rotRadS = 10f
                };
                var id = sim.tracker.Add(args.x, args.z, args.yaw, args.radius);
                sim.book.Spawn(id, args);
                sim.book.SetMove(id, 380.5f, args.z);
                var warmup = (int)Math.Ceiling((caps[i] / rates[i] + 0.5f) / Dt);
                for (var tick = 0; tick < warmup; tick++)
                    sim.Tick(Dt);
                var before = Pose(sim, id).x;
                sim.Tick(Dt);
                var atSpeed = Pose(sim, id).x;
                sim.book.Stop(id);
                for (var tick = 0; tick < 30; tick++)
                    sim.Tick(Dt);
                var distance = Pose(sim, id).x - atSpeed;
                var expected = caps[i] * caps[i] / (2f * brakes[i]);
                Check(names[i] + " stops within its budget",
                    Math.Abs((atSpeed - before) / Dt - caps[i]) < 0.01f
                        && Math.Abs(distance - expected) < 0.01f && distance <= budgets[i],
                    distance.ToString("F3") + " m");
            }

            var map = new MapData(200, 40);
            var tracker = new UnitTracker(1, 0f, 0f, 10f, 20, 4);
            var flow = new FlowField(0f, 0f, 10f, 20, 4);
            var book = new OrderBook(1, map, tracker, flow, 1234u, null, terrainSpeeds);
            var vehicle = new SpawnArgs
            {
                x = 20.5f, z = 15.5f, yaw = MathF.PI / 2f, hp = 50f, radius = 1f,
                topSpeed = 10f, reverseSpeed = 4f, reverseMoveDistance = 15f,
                forwardAcceleration = 10f, reverseAcceleration = 4f, braking = 20f,
                rotRadS = 1f, locomotion = LocomotionClass.Wheeled
            };
            var car = tracker.Add(vehicle.x, vehicle.z, vehicle.yaw, vehicle.radius);
            map.SetCell(20, 15, TerrainType.Rough, 0);
            book.Spawn(car, vehicle);
            book.SetMove(car, 100.5f, vehicle.z);
            book.Tick(Dt, Dt);
            TrackedUnit position;
            tracker.TryGet(car, out position);
            Check("rough-terrain launch scales forward acceleration",
                Math.Abs(position.x - vehicle.x - 0.5f * 6.4f * Dt * Dt) < 0.00001f,
                (position.x - vehicle.x).ToString("F6") + " m");
            for (var tick = 2; tick <= 90; tick++)
                book.Tick(Dt, tick * Dt);

            tracker.TryGet(car, out position);
            var roughStart = position.x;
            map.SetCell((int)roughStart, 15, TerrainType.Rough, 0);
            book.Tick(Dt, 91 * Dt);
            tracker.TryGet(car, out position);
            Check("entering rough ground brakes instead of jumping to the cap",
                Math.Abs((position.x - roughStart) - (10f * Dt - 10f * Dt * Dt)) < 0.0001f,
                (position.x - roughStart).ToString("F6") + " m");
            map.SetCell((int)roughStart, 15, TerrainType.Even, 0);

            var reverseStart = position.x;
            var destination = reverseStart - 8f;
            book.SetMove(car, destination, vehicle.z);
            book.Tick(Dt, 92 * Dt);
            tracker.TryGet(car, out position);
            var firstReverseTick = position.x;
            var turned = false;
            var previous = firstReverseTick;
            var peak = previous;
            for (var tick = 93; tick <= 300 && book.GetOrder(car) != UnitOrder.Idle; tick++)
            {
                book.Tick(Dt, tick * Dt);
                tracker.TryGet(car, out position);
                peak = Math.Max(peak, position.x);
                turned |= position.x < previous;
                previous = position.x;
            }
            Check("reverse brakes to zero before backing up and stops inside the arrival radius",
                firstReverseTick > reverseStart && turned && peak - reverseStart < 2.6f
                    && Math.Abs(position.x - destination) <= OrderBook.ArrivalM
                    && book.GetOrder(car) == UnitOrder.Idle,
                "braking travel " + (peak - reverseStart).ToString("F3") + " m");
        }

        static void ScenarioMoveArrival()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0);
            sim.book.SetMove(id, 55f + OrderBook.ArrivalM - 0.25f, 55f);
            sim.Tick(Dt);
            Check("Move completes inside the arrival radius",
                sim.book.GetOrder(id) == UnitOrder.Idle && Pose(sim, id).x == 55f,
                "inside threshold holds position");
            sim.book.SetMove(id, 55f + OrderBook.ArrivalM + 0.25f, 55f);
            sim.Tick(Dt);
            Check("Move takes a step outside the arrival radius",
                sim.book.GetOrder(id) == UnitOrder.Move && Pose(sim, id).x > 55f,
                "outside threshold moves");
        }

        static void ScenarioPriorityMove()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(85f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetPriorityMove(id, 175f, 55f);
            sim.Tick(Dt);
            Check("Priority Move fires and keeps moving",
                sim.book.GetOrder(id) == UnitOrder.PriorityMove && Pose(sim, id).x > 55f
                && sim.book.FiredShots.Count == 1, "enemy within 50 m");
        }

        static void ScenarioAttackMoveResume()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(95f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetAttackMove(id, 175f, 55f);
            sim.Tick(Dt);
            Check("Attack Move stops and fires on contact",
                sim.book.GetOrderState(id).holding && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 1, "enemy at 40 m");

            var margin = 50f * OrderBook.ResumeMargin;
            sim.tracker.Move(enemy, 55f + (50f + margin) / 2f, 55f, 0f);
            sim.Tick(Dt);
            Check("Attack Move stays stopped within the resume margin",
                sim.book.GetOrderState(id).holding && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 0, "enemy outside weapon range, inside hysteresis");

            sim.tracker.Move(enemy, 56f + margin, 55f, 0f);
            sim.Tick(Dt);
            Check("Attack Move resumes past the margin",
                !sim.book.GetOrderState(id).holding && Pose(sim, id).x > 55f
                && sim.book.GetOrder(id) == UnitOrder.AttackMove, "original destination retained");
        }

        static void ScenarioChaseTargetDeath()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(125f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetChase(id, enemy);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 175f, 55f);
            sim.Tick(Dt);
            Check("Chase advances toward an out-of-range target",
                Pose(sim, id).x > 55f && sim.book.FiredShots.Count == 0, "enemy starts at 70 m");

            sim.tracker.Move(enemy, 85f, 55f, 0f);
            var x = Pose(sim, id).x;
            sim.Tick(Dt);
            Check("Chase holds and fires within its hold distance",
                Pose(sim, id).x == x && sim.book.FiredShots.Count == 1, "enemy inside 45 m");

            sim.book.SetHP(enemy, 0f);
            sim.Tick(Dt);
            Check("Chase advances the queue when its target dies",
                sim.book.GetOrder(id) == UnitOrder.Move && sim.book.GetOrderState(id).destX == 175f,
                "next queued destination becomes active");
        }

        static void ScenarioAttackGroundOverride()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(55f, 75f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetChase(id, enemy);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 175f, 55f);
            sim.book.SetAttackGround(id, 125f, 55f);
            sim.Tick(Dt);
            Check("Attack Ground overrides the chase and approaches range",
                sim.book.GetOrder(id) == UnitOrder.AttackGround && Pose(sim, id).x > 55f
                && sim.book.FiredShots.Count == 0 && sim.book.CopyQueue(id, new OrderState[1]) == 0,
                "fresh ground order clears queued move");

            sim.book.SetAttackGround(id, 85f, 55f);
            var x = Pose(sim, id).x;
            sim.Tick(Dt);
            var shots = sim.book.FiredShots;
            Check("Attack Ground fires at the point instead of the nearer enemy",
                Pose(sim, id).x == x && shots.Count == 1 && shots[0].dx > 0.99f
                && Math.Abs(shots[0].dz) < 0.01f, "eastward ground point, enemy north");
        }

        static void ScenarioIdleAndHide()
        {
            var sim = new CommandSim(simRays);
            var id = sim.SpawnTank(55f, 55f, 0, OrderTestWeapon());
            sim.tracker.Move(id, 55f, 55f, MathF.PI * 0.5f);
            var enemy = sim.SpawnTank(85f, 55f, 1);
            sim.book.SetHoldFire(enemy);
            sim.book.SetIdle(id);
            sim.Tick(Dt);
            Check("Idle fires without advancing",
                sim.book.GetOrder(id) == UnitOrder.Idle && Pose(sim, id).x == 55f
                && sim.book.FiredShots.Count == 1, "in-range enemy");

            sim.book.SetHide(id);
            var firedBefore = sim.firedTotal;
            for (var tick = 0; tick < 30; tick++)
                sim.Tick(Dt);
            Check("Hide holds and suppresses fire after cooldown",
                sim.book.GetOrder(id) == UnitOrder.Hide && Pose(sim, id).x == 55f
                && sim.firedTotal == firedBefore, "open ground, same in-range enemy");
        }

        static void ScenarioMortarMobility()
        {
            var sim = new CommandSim(simRays);
            var id = sim.tracker.Add(55f, 55f, 0f, 2.5f);
            var spawn = new SpawnArgs
            {
                x = 55f, z = 55f, hp = 82f, radius = 2.5f, topY = 2f,
                topSpeed = 17.78f, reverseSpeed = 2.5f, reverseMoveDistance = 15f,
                rotRadS = 48f * MathF.PI / 180f, turnRadius = 0f,
                domain = DirectFireDomain.Vehicle, slots = new SlotArgs[0]
            };
            sim.book.Spawn(id, spawn);
            sim.book.SetMove(id, 55f, 45f);
            for (var i = 0; i < 30; i++)
                sim.Tick(Dt);
            TrackedUnit unit;
            sim.tracker.TryGet(id, out unit);
            Check("carrier backs up slowly without changing facing",
                Math.Abs(unit.yaw) < 0.001f && Math.Abs(unit.z - 52.5f) < 0.05f,
                "z=" + unit.z.ToString("F2") + ", yaw=" + unit.yaw.ToString("F2"));

            sim.book.SetMove(id, 95f, unit.z);
            sim.Tick(Dt);
            sim.tracker.TryGet(id, out unit);
            Check("carrier pivots without translating before a forward move",
                Math.Abs(unit.x - 55f) < 0.01f && unit.yaw > 0f,
                "x=" + unit.x.ToString("F2") + ", yaw=" + unit.yaw.ToString("F2"));
        }

        static void ScenarioMortarBrowning()
        {
            foreach (var front in new[] { true, false })
            {
                var sim = new CommandSim(simRays);
                var id = sim.tracker.Add(55f, 55f, 0f, 2.5f);
                sim.book.Spawn(id, new SpawnArgs
                {
                    x = 55f, z = 55f, hp = 82f, radius = 2.5f, topY = 2f,
                    domain = DirectFireDomain.Vehicle,
                    slots = new[] { new SlotArgs(), new SlotArgs
                    {
                        damage = 13.333333f, period = 0.75f, maxRange = 500f,
                        traverseHalfRad = 15f * MathF.PI / 180f,
                        traverseRadS = 90f * MathF.PI / 180f, muzzleForwardM = 2.5f
                    } }
                });
                var enemy = sim.SpawnInf(front ? 55f : 95f, front ? 95f : 55f, 1);
                sim.book.SetHoldFire(enemy);
                sim.Tick(Dt);
                var shots = sim.book.FiredShots;
                Check(front ? "Browning fires from the front muzzle" : "Browning holds outside its traverse",
                    front ? shots.Count == 1 && Math.Abs(shots[0].oz - 57.5f) < 0.001f : shots.Count == 0,
                    "shots=" + shots.Count);
            }
        }

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
        }

        static void ScenarioTankCannonTraverse()
        {
            foreach (var bearing in new[] { -1f, 1f })
            {
                var sim = new CommandSim(simRays);
                const float x = 150.5f;
                const float z = 150.5f;
                var id = sim.tracker.Add(x, z, 0f, 3f);
                sim.book.Spawn(id, new SpawnArgs
                {
                    x = x, z = z, hp = 180f, radius = 3f, topY = 3f,
                    domain = DirectFireDomain.Vehicle, locomotion = LocomotionClass.Track,
                    rotRadS = 0f,
                    slots = new[] { new SlotArgs
                    {
                        damage = 132f, period = 8f, maxRange = 4000f,
                        traverseHalfRad = MathF.PI, traverseRadS = MathF.PI / 6f
                    } }
                });
                sim.book.SetAttackGround(id, x + bearing * 50f, z);
                var firedAt = 0f;
                for (var i = 0; i < 110 && firedAt == 0f; i++)
                {
                    sim.Tick(Dt);
                    if (sim.book.FiredShots.Count > 0)
                        firedAt = sim.clock;
                }
                var hullYaw = Pose(sim, id).yaw;
                var turretYaw = sim.book.VisualMountYaw(id, 0, hullYaw);
                Check("tank cannon traverses " + (bearing < 0f ? "left" : "right") + " without hull rotation",
                    firedAt >= 2.93f && firedAt <= 3.01f && Math.Abs(hullYaw) < 0.0001f
                        && Math.Abs(turretYaw - bearing * MathF.PI / 2f) <= OrderBook.AimEpsilonRad,
                    "first fire " + firedAt.ToString("F2") + "s, turret yaw " + turretYaw.ToString("F3"));
            }
        }

        static void ScenarioIndependentMounts()
        {
            var sim = new CommandSim(simRays);
            var fixedGun = new SlotArgs { damage = 150f, period = 8f, maxRange = 500f };
            var browning = new SlotArgs
            {
                damage = 10f, period = 1f, maxRange = 500f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 2.1f,
                limitElevation = true, minElevationRad = -0.785f,
                maxElevationRad = 1.57f, elevationRadS = 2.4f
            };
            var id = sim.SpawnTank(50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.book.SetAttackGround(id, 50.5f, 70.5f);
            var sawSecondaryOnly = false;
            var sawIndependentVisualAim = false;
            for (var i = 0; i < 35; i++)
            {
                sim.Tick(Dt);
                var shots = sim.book.FiredShots;
                if (shots.Count == 1 && shots[0].damage == browning.damage)
                {
                    sawSecondaryOnly = true;
                    var pose = Pose(sim, id);
                    var hullTurn = pose.yaw + 0.6f;
                    var primaryYaw = sim.book.VisualMountYaw(id, 0, hullTurn);
                    var secondaryYaw = sim.book.VisualMountYaw(id, 1, pose.yaw);
                    var secondaryAfterHullTurn = sim.book.VisualMountYaw(id, 1, hullTurn);
                    var targetYaw = MathF.Atan2(50.5f - pose.x, 70.5f - pose.z);
                    sawIndependentVisualAim |= Math.Abs(primaryYaw - hullTurn) < 0.0001f
                        && Math.Abs(secondaryYaw - targetYaw) < 0.15f
                        && Math.Abs(secondaryAfterHullTurn - secondaryYaw) < 0.0001f;
                }
            }
            Check("secondary mount fires before fixed primary aligns", sawSecondaryOnly, "independent slot traverse");
            Check("visual mount yaw exposes independent aim while fixed mount tracks hull",
                sawIndependentVisualAim,
                "fixed mount follows hull turns while a full-traverse mount retains world bearing");

            sim = new CommandSim(simRays);
            fixedGun.limitElevation = true;
            fixedGun.minElevationRad = 0f;
            fixedGun.maxElevationRad = 0.5f;
            fixedGun.elevationRadS = 2f;
            id = sim.SpawnTank(50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.book.SetAttackGround(id, 65.5f, 50.5f);
            var sawSecondary = false;
            var sawPrimary = false;
            for (var i = 0; i < 20; i++)
            {
                sim.Tick(Dt);
                foreach (var shot in sim.book.FiredShots)
                {
                    sawSecondary |= shot.damage == browning.damage;
                    sawPrimary |= shot.damage == fixedGun.damage;
                }
            }
            Check("depression allows only the secondary to fire below muzzle", sawSecondary && !sawPrimary,
                "shared target, different mount elevation limits");
        }

        static float DamageFromWeapon(int weaponId)
        {
            var sim = new CommandSim(simRays);
            var shooter = sim.SpawnInf(50.5f, 50.5f, 0, weaponId, damage: 6f);
            var target = sim.SpawnInf(55.5f, 50.5f, 1, 0, 17);
            sim.book.SetHoldFire(target);
            sim.book.SetChase(shooter, target);
            for (var i = 0; i < 60 && sim.firedTotal == 0; i++)
                sim.Tick(Dt);
            return 10f - sim.book.HP(target);
        }

        static FiredShot FireFromMount(float movingSigma, float speedReduction, bool moving,
            out float continuedTravel)
        {
            var sim = new CommandSim(simRays);
            var mount = new SlotArgs
            {
                damage = 1f, period = 2f, maxRange = 200f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 100f,
                movingSigmaIncrease = movingSigma, firingSpeedReduction = speedReduction
            };
            var shooter = sim.SpawnTank(50.5f, 50.5f, 0, new[] { mount });
            sim.tracker.Move(shooter, 50.5f, 50.5f, (float)(Math.PI / 2));
            var target = sim.SpawnTank(150.5f, 50.5f, 1);
            sim.book.SetHoldFire(target);
            if (moving)
                sim.book.SetPriorityMove(shooter, 250.5f, 50.5f);
            else
                sim.book.SetAttackGround(shooter, 150.5f, 50.5f);
            for (var i = 0; i < 120 && sim.firedTotal == 0; i++)
                sim.Tick(Dt);
            if (sim.firedTotal == 0)
            {
                continuedTravel = 0f;
                return default(FiredShot);
            }
            var shot = sim.book.FiredShots[0];
            for (var i = 0; i < 12; i++)
                sim.Tick(Dt);
            TrackedUnit unit;
            sim.tracker.TryGet(shooter, out unit);
            continuedTravel = (unit.x - shot.ox);
            return shot;
        }

        static void ScenarioMountMovementPenalties()
        {
            float freeTravel, reducedTravel, unused;
            var free = FireFromMount(0f, 0f, true, out freeTravel);
            var penalized = FireFromMount(0.05f, 4f, true, out reducedTravel);
            Check("changing mount changes aim while moving", free.damage > 0f && penalized.damage > 0f
                && Math.Abs(free.dz - penalized.dz) > 0.001f, "same weapon and seed");
            Check("firing mount reduces carrier travel while cycling", freeTravel > reducedTravel + 0.5f
                && reducedTravel > 0f, freeTravel.ToString("F2") + " / " + reducedTravel.ToString("F2") + " m");
            var stationary = FireFromMount(0f, 0f, false, out unused);
            var stationaryWithPenalty = FireFromMount(0.05f, 4f, false, out unused);
            Check("stationary accuracy ignores moving penalty", stationary.damage > 0f
                && stationary.dx == stationaryWithPenalty.dx && stationary.dy == stationaryWithPenalty.dy
                && stationary.dz == stationaryWithPenalty.dz, "same seeded shot");
        }

        static void ScenarioWeaponProtection()
        {
            var pulse = DamageFromWeapon(17);
            var other = DamageFromWeapon(19);
            Check("protection applies only to the matching weapon", Math.Abs(other - pulse - 1f) < 0.01f,
                "protected vs other: " + pulse.ToString("F2") + " / " + other.ToString("F2"));
            Check("Pulse protection makes the median landed hit lethal",
                OrderBook.ApplyWeaponProtection(19f, 9f) == 10f
                && OrderBook.ApplyWeaponProtection(18.9f, 9f) < 10f
                && OrderBook.ApplyWeaponProtection(9.5f, 9f) == 1f,
                "9 HP flat protection and the direct-fire chip floor");
        }

        static float DistTo(OrderBook book, UnitTracker tracker, int id, float x, float z)
        {
            TrackedUnit u;
            tracker.TryGet(id, out u);
            float dx = u.x - x;
            float dz = u.z - z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        static float WrapPi(float a)
        {
            while (a > Math.PI)
                a -= (float)(Math.PI * 2.0);
            while (a <= -Math.PI)
                a += (float)(Math.PI * 2.0);
            return a;
        }

        static void ScenarioQueuedLegsRunInOrder()
        {
            Console.WriteLine("A: three queued legs run in order");
            CommandSim sim = new CommandSim(simRays);
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.SetMove(id, 150.5f, 50.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 150.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 50.5f, 150.5f);
            Check("two legs queued", sim.book.QueuedCount(id) == 2, "count=" + sim.book.QueuedCount(id));
            float nearFirst = 999f;
            float nearSecond = 999f;
            float t = 0f;
            while (t < 400f && sim.book.GetOrder(id) != UnitOrder.Idle)
            {
                sim.Tick(Dt);
                t += Dt;
                float d1 = DistTo(sim.book, sim.tracker, id, 150.5f, 50.5f);
                if (d1 < nearFirst)
                    nearFirst = d1;
                float d2 = DistTo(sim.book, sim.tracker, id, 150.5f, 150.5f);
                if (d2 < nearSecond)
                    nearSecond = d2;
            }
            Check("queue drains to Idle", sim.book.GetOrder(id) == UnitOrder.Idle, "t=" + t.ToString("F1") + "s");
            Check("first leg visited (<3m)", nearFirst < 3f, nearFirst.ToString("F2") + "m");
            Check("second leg visited (<3m)", nearSecond < 3f, nearSecond.ToString("F2") + "m");
            Check("ends at final dest (<2.5m)", DistTo(sim.book, sim.tracker, id, 50.5f, 150.5f) < 2.5f,
                DistTo(sim.book, sim.tracker, id, 50.5f, 150.5f).ToString("F2") + "m");
        }

        static void ScenarioQueueFromIdleIssuesAtOnce()
        {
            Console.WriteLine("B: queue from Idle issues immediately");
            CommandSim sim = new CommandSim(simRays);
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 50.5f);
            Check("order is Move at once", sim.book.GetOrder(id) == UnitOrder.Move, sim.book.GetOrder(id).ToString());
            Check("nothing queued", sim.book.QueuedCount(id) == 0, "count=" + sim.book.QueuedCount(id));
        }

        static void ScenarioStopClearsQueue()
        {
            Console.WriteLine("C: Stop clears the queue and holds");
            CommandSim sim = new CommandSim(simRays);
            int id = sim.SpawnInf(50.5f, 50.5f, 0);
            sim.book.SetMove(id, 150.5f, 50.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 150.5f, 150.5f);
            sim.book.QueuePointOrder(id, UnitOrder.Move, 50.5f, 150.5f);
            sim.book.Stop(id);
            Check("order is Idle", sim.book.GetOrder(id) == UnitOrder.Idle, sim.book.GetOrder(id).ToString());
            Check("queue empty", sim.book.QueuedCount(id) == 0, "count=" + sim.book.QueuedCount(id));
            TrackedUnit start;
            sim.tracker.TryGet(id, out start);
            float t = 0f;
            float drift = 0f;
            while (t < 3f)
            {
                sim.Tick(Dt);
                t += Dt;
                float d = DistTo(sim.book, sim.tracker, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("holds position (<1m)", drift < 1f, drift.ToString("F2") + "m");
        }

        static void ScenarioHoldFire()
        {
            Console.WriteLine("D: hold fire faces the enemy, never shoots");
            CommandSim sim = new CommandSim(simRays);
            int id = sim.SpawnInf(100.5f, 100.5f, 0);
            int tank = sim.SpawnTank(150f, 100f, 1);
            sim.book.SetIdle(tank);
            sim.book.SetHoldFire(id);
            TrackedUnit start;
            sim.tracker.TryGet(id, out start);
            float t = 0f;
            float drift = 0f;
            while (t < 6f)
            {
                sim.Tick(Dt);
                t += Dt;
                float d = DistTo(sim.book, sim.tracker, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("never fires", sim.firedTotal == 0, sim.firedTotal + " shots");
            Check("never moves (<0.5m)", drift < 0.5f, drift.ToString("F2") + "m");
            Check("order still HoldFire", sim.book.GetOrder(id) == UnitOrder.HoldFire, sim.book.GetOrder(id).ToString());
            TrackedUnit u;
            sim.tracker.TryGet(id, out u);
            TrackedUnit e;
            sim.tracker.TryGet(tank, out e);
            float err = WrapPi((float)Math.Atan2(e.x - u.x, e.z - u.z) - u.yaw);
            if (err < 0f)
                err = -err;
            Check("faces the enemy (<0.2rad)", err < 0.2f, err.ToString("F3") + "rad");
        }
    }
}
