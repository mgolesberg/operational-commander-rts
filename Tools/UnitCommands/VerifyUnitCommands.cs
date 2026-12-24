using System;
using System.Collections.Generic;
using Sim.Core;
using Sim.Protocol;

// Headless order-queue + hold-fire checks (F-001). Every order is issued
// as a Command through Simulation.Step on the fixed 0.1 s tick; every read
// goes through IGameplayOrderView. The retired direct-GameplayUnits path
// (unbound map plus tracker and variable-dt Tick) is deleted, so this gate
// exercises the same command path the live game uses.
// Scenarios: queued legs run in order, shift-from-idle issues at once,
// Stop clears the queue, hold-fire faces the enemy without moving or
// firing. (Full seven-order coverage belongs to F-006.)
namespace OCP
{
    public static class UnitCommandVerify
    {
        const float Dt = 1f / 10f;
        static int failures;

        public static int Run(string terrainCsv)
        {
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
            ScenarioIdleAndHoldFire();
            ScenarioHealthBars();
            ScenarioTransport();
            ScenarioTransportDirectFire();
            ScenarioInteriorPassengerProtection();
            Console.WriteLine(failures == 0 ? "UNITCOMMANDS OK" : "UNITCOMMANDS FAIL (" + failures + ")");
            return failures;
        }

        static int SpawnInf(GameplaySim sim, float x, float z, int side, int weaponId = 0,
            int resistedWeaponId = 0, int damage = 8330, bool unarmed = false)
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
            a.resistedWeaponId = resistedWeaponId;
            a.damageReduction = 1000;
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
            a.slots = unarmed ? new SlotArgs[0] : new[] { sl };
            return sim.Spawn(a);
        }

        static int SpawnTank(GameplaySim sim, float x, float z, int side, SlotArgs[] slots = null,
            int inside = 0, int outside = 0, int directArmor = 0)
        {
            var a = new SpawnArgs();
            a.x = x;
            a.z = z;
            a.yaw = side == 0 ? 1.5707963f : -1.5707963f;
            a.side = side;
            a.domain = DirectFireDomain.Vehicle;
            a.hp = 200000;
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
            return sim.Spawn(a);
        }

        static void ScenarioTransport()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var vehicle = SpawnTank(sim, 100f, 100f, 0, null, 1, 1);
            var interior = SpawnInf(sim, 87f, 100f, 0);
            var exterior = SpawnInf(sim, 86f, 100f, 0);
            var overflow = SpawnInf(sim, 85f, 100f, 0);
            var enemy = SpawnTank(sim, 90f, 120f, 1, null, 0, 1);
            sim.Order(enemy, UnitOrder.HoldFire);
            Check("transport validates board orders",
                sim.Order(interior, UnitOrder.Board, target: enemy) != CommandResult.Accepted
                && sim.Order(vehicle, UnitOrder.Board, target: enemy) != CommandResult.Accepted
                && sim.Order(interior, UnitOrder.Board, target: -1) != CommandResult.Accepted,
                "enemy carrier, non-infantry and invalid target");
            sim.Order(interior, UnitOrder.Board, target: vehicle);
            // Let the first passenger board from outside the boarding radius.
            sim.Step(80);
            sim.Order(exterior, UnitOrder.Board, target: vehicle);
            sim.Order(overflow, UnitOrder.Board, target: vehicle);
            sim.Step(100);
            Check("transport approaches, fills interior first and rejects overflow",
                sim.View.IsInside(interior) && sim.View.IsRiding(exterior) && !sim.View.IsInside(exterior)
                && !sim.View.IsRiding(overflow) && sim.View.GetOrder(overflow) == UnitOrder.Idle,
                "1 interior + 1 exterior, 3 infantry");

            sim.Order(overflow, UnitOrder.HoldFire);
            sim.firedTotal = 0;
            sim.Order(interior, UnitOrder.AttackGround, 125f, 110f);
            sim.Order(exterior, UnitOrder.AttackGround, 125f, 110f);
            sim.Order(vehicle, UnitOrder.Move, 125f, 100f);
            sim.Step(60);
            TrackedUnit hull = sim.Pose(vehicle);
            TrackedUnit inside = sim.Pose(interior);
            TrackedUnit outside = sim.Pose(exterior);
            Check("mounted riders follow the hull with no firing",
                hull.x > 115f && Math.Abs(inside.x - hull.x) < 0.01f
                && Math.Abs(outside.x - hull.x) <= 2.51f
                && Math.Abs(sim.View.BaseY(exterior) - sim.View.BaseY(vehicle) - 3f) < 0.01f
                && sim.firedTotal == 0, "60 ticks, 0 shots");
            sim.Damage(interior, 2000);
            var before = sim.View.HP(exterior);
            sim.Damage(exterior, 2000);
            Check("interior shields blast while exterior takes resolved damage",
                sim.View.HP(interior) == sim.View.MaxHP(interior) && sim.View.HP(exterior) == before - 2000L,
                "2 HP resolved blast damage");
            Check("unload clears both seats and returns riders to the ground",
                sim.Unload(vehicle) == CommandResult.Accepted && !sim.View.IsRiding(interior)
                && !sim.View.IsRiding(exterior) && sim.View.BaseY(exterior) == 0f
                && sim.Unload(vehicle) != CommandResult.Accepted,
                "both seats released, second unload is a no-op");
            sim.Order(interior, UnitOrder.Board, target: vehicle);
            sim.Step(60);
            var reboarded = sim.View.IsInside(interior);
            sim.Damage(vehicle, 1000000);
            sim.Step();
            Check("vehicle loss dismounts surviving riders",
                reboarded && !sim.View.IsAlive(vehicle) && sim.View.IsAlive(interior)
                && !sim.View.IsRiding(interior) && sim.View.HP(interior) == 7500L,
                "10 HP rider loses 2.5 HP on emergency exit");
        }

        static void ScenarioTransportDirectFire()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var vehicle = SpawnTank(sim, 100f, 100f, 0, null, 1, 1);
            // Riders carry no guns here: every Order steps the world, and
            // armed spawn-default Idle boarders would fire during setup.
            // (Their guns never mattered: riding sets HoldFire in one tick.)
            var interior = SpawnInf(sim, 96f, 100f, 0, 0, 0, 8330, true);
            var exterior = SpawnInf(sim, 104f, 100f, 0, 0, 0, 8330, true);
            var gun = new SlotArgs { damage = 30000, period = 1f, maxRange = 50f,
                traverseHalfRad = (float)Math.PI };
            var shooter = SpawnTank(sim, 120f, 102.5f, 1, new[] { gun });
            // Silence the shooter first: it is already on the map because
            // Simulation forbids post-tick spawns.
            sim.Order(shooter, UnitOrder.HoldFire);
            sim.Order(interior, UnitOrder.Board, target: vehicle);
            sim.Order(exterior, UnitOrder.Board, target: vehicle);
            // The Simulation command path refuses a chase on an embarked
            // unit outright (Invalid, order retained); the old direct-call
            // drop-to-Idle inside ChaseAct is unreachable through Step.
            // The rider dies on the lethal shot below and leaves the
            // registry, so its seat position is captured before the chase.
            TrackedUnit rider = sim.Pose(exterior);
            var chaseInterior = sim.Order(shooter, UnitOrder.Chase, target: interior);
            Check("direct chase refuses an interior target",
                chaseInterior == CommandResult.Invalid
                && sim.View.GetOrder(shooter) == UnitOrder.HoldFire
                && sim.View.FiredShots.Count == 0,
                "order retained, no shot at the interior rider");
            var chaseExterior = sim.Order(shooter, UnitOrder.Chase, target: exterior);
            Check("chase accepted on exterior rider", chaseExterior == CommandResult.Accepted,
                chaseExterior.ToString());
            // F-045: HoldFire no longer pre-aims the hull during setup, so
            // the slow (1 rad/s) hull needs one more tick to finish turning
            // onto the rider before the fixed turret can fire.
            sim.Step();
            // Evaluate the ray at the rider's own x: the exterior seat rides
            // at hull yaw, so extrapolating to a fixed x bakes the seat
            // angle into the expectation. At the rider the ray must meet the
            // center of the one-meter seated profile on the 3 m deck.
            var aimY = 0f;
            if (sim.View.FiredShots.Count == 1)
            {
                var shot = sim.View.FiredShots[0];
                aimY = shot.oy + shot.dy * (rider.x - shot.ox) / shot.dx;
            }
            Check("direct fire aims at the center of the one-meter seated profile",
                Math.Abs(aimY - 3.5f) < 0.01f,
                "aim height " + aimY.ToString("F3") + " m at rider x=" + rider.x.ToString("F2")
                + ", 3 m deck, expected 3.5 m");
            Check("a single exterior rider hit damages both passenger and hull",
                sim.firedTotal == 1 && !sim.View.IsAlive(exterior)
                && sim.View.HP(vehicle) < sim.View.MaxHP(vehicle),
                "shots=" + sim.firedTotal + ", HP exterior / carrier / interior: "
                    + sim.View.HP(exterior) + " / " + sim.View.HP(vehicle) + " / " + sim.View.HP(interior));
        }

        static void ScenarioInteriorPassengerProtection()
        {
            const int samples = 256;
            for (var lane = 0; lane < 2; lane++)
            {
                int total = 0;
                var expectedDamage = true;
                for (var i = 0; i < samples; i++)
                {
                    // Fresh world per round: Simulation units cannot be
                    // spawned or healed after the first tick, so each round
                    // replays the same opening shot from the same seed.
                    var sim = GameplaySim.Flat(400, 400, 1234u, 64);
                    var hull = SpawnTank(sim, 100f, 100f, 0, null, 2, 0, lane == 0 ? 0 : 50000);
                    // Riders carry no guns here: every Order steps the world,
                    // and armed spawn-default Idle boarders would fire (and
                    // die) during setup. Their guns never mattered.
                    var first = SpawnInf(sim, 96f, 100f, 0, 0, 0, 8330, true);
                    var second = SpawnInf(sim, 104f, 100f, 0, 0, 0, 8330, true);
                    var gun = new SlotArgs { damage = 16000, period = 0.05f, maxRange = 50f };
                    var shooter = SpawnTank(sim, 120f, 100f, 1, new[] { gun });
                    sim.Order(shooter, UnitOrder.HoldFire);
                    sim.Order(first, UnitOrder.Board, target: hull);
                    sim.Order(second, UnitOrder.Board, target: hull);
                    sim.Order(shooter, UnitOrder.Chase, target: hull);
                    total += sim.View.FiredShots.Count;
                    expectedDamage &= (sim.View.HP(hull) < 200000) == (lane == 0);
                    expectedDamage &= sim.View.IsInside(first) && sim.View.IsInside(second)
                        && sim.View.HP(first) == 10000 && sim.View.HP(second) == 10000;
                }
                Check(lane == 0 ? "damaging hull hits leave interior passengers unharmed"
                    : "fully armored hull stops direct damage",
                    total == samples && expectedDamage, samples + " shots");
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
                damage = 1000, period = 0.1f, maxRange = 50f,
                traverseHalfRad = MathF.PI, traverseRadS = 1000f
            } };
        }

        static float DistTo(GameplaySim sim, int id, float x, float z)
        {
            TrackedUnit u = sim.Pose(id);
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

        static void Check(string name, bool pass, string detail)
        {
            Console.WriteLine("  [" + (pass ? "PASS" : "FAIL") + "] " + name + " -- " + detail);
            if (!pass)
                failures++;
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
                var sim = GameplaySim.Flat(400, 400, 1234u, 64);
                // Deliberately cross locomotion and combat domain to catch a domain-based branch.
                var domain = i == 0 || i == 6 ? DirectFireDomain.Vehicle : DirectFireDomain.Infantry;
                var id = sim.Spawn(new SpawnArgs
                {
                    x = 50.5f, z = 50.5f, hp = 10000, radius = 0.5f, topY = 2f,
                    domain = domain, locomotion = classes[i]
                });
                // Raise the plateau after the spawn, so the spawn reads the
                // flat datum and the tick reads the raised ground. Sim
                // construction is add-only (D-068): the plateau is new.
                if (!sim.Construct(PlateauPatch(4800, 4800, 5200, 5200)))
                    throw new InvalidOperationException("Plateau patch rejected.");
                // Construct steps the world once, so the climb is read across
                // two ticks: the construction tick plus one more.
                var firstExpected = i == 0 || i == 5 ? Dt : 3f;
                var climbed = sim.View.BaseY(id);
                sim.Step();
                var expected = i == 0 || i == 5 ? 2f * Dt : 3f;
                var actual = sim.View.BaseY(id);
                Check("height follows " + classes[i] + " locomotion (" + domain + ")",
                    Math.Abs(actual - expected) < 0.0001f && Math.Abs(climbed - firstExpected) < 0.0001f,
                    actual.ToString("F4") + "m");
            }
        }

        // Flat-topped height patch with datum-matching edges, so the feature
        // stitches into the base terrain (see TerrainSurface.MatchesBoundary).
        static SurfacePatch PlateauPatch(int left, int bottom, int right, int top)
        {
            const int spacing = 100;
            int cols = (right - left) / spacing + 1;
            int rows = (top - bottom) / spacing + 1;
            var heights = new int[cols * rows];
            for (int r = 1; r < rows - 1; r++)
                for (int c = 1; c < cols - 1; c++)
                    heights[r * cols + c] = 300;
            return new SurfacePatch(7, FeatureKind.Berm, 0, 0, SurfaceFlags.None,
                left, bottom, right, top, spacing, heights);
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
                    var sim = GameplaySim.Flat(30, 30, 1234u, 1, table, map);
                    var id = SpawnTerrainProbe(sim, (LocomotionClass)(c + 1), startX, 5.5f, topSpeed);
                    sim.Order(id, UnitOrder.Move, 13.5f, 5.5f);
                    TrackedUnit pose = sim.Pose(id);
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

            var demoMap = new MapData(200, 200);
            MapPresets.PaintDemo(demoMap);
            var arrival = new int[2];
            var factors = new[] { 1f, 0.64f };
            for (var lane = 0; lane < 2; lane++)
            {
                var sim = GameplaySim.Flat(200, 200, 1234u, 2, table, demoMap);
                for (var k = 0; k < 2; k++)
                {
                    var z = MapPresets.SpeedLaneZ(k);
                    var yaw = MathF.PI / 2f;
                    sim.Spawn(new SpawnArgs
                    {
                        x = MapPresets.SpeedLaneStartX, z = z, yaw = yaw, hp = 48000, radius = 1f, topY = 2f,
                        domain = DirectFireDomain.Vehicle, locomotion = LocomotionClass.Wheeled,
                        topSpeed = 34.72222f, forwardAcceleration = 9.920635f, braking = 17.36111f,
                        turnRadius = 8f, rotRadS = MathF.PI / 3f
                    });
                }
                sim.Order(lane, UnitOrder.Move, MapPresets.SpeedLaneEndX, MapPresets.SpeedLaneZ(lane));
                for (var tick = 1; tick <= 300; tick++)
                {
                    sim.Step();
                    if (arrival[lane] == 0 && sim.View.GetOrder(lane) == UnitOrder.HoldFire)
                        arrival[lane] = tick;
                }
            }
            for (var lane = 0; lane < 2; lane++)
            {
                var cap = 34.72222f * factors[lane];
                var distance = 60f - Sim.Core.Simulation.GameplayUnits.ArrivalM * 0.75f;
                var ramp = 9.920635f * factors[lane];
                var peak = Math.Min(cap, Math.Sqrt(2 * distance / (1 / ramp + 1 / 17.36111)));
                var expected = distance / peak + peak / (2 * ramp) + peak / (2 * 17.36111);
                Check(lane == 0 ? "road lane Move arrival" : "rough lane Move arrival",
                    arrival[lane] > 0 && Math.Abs(arrival[lane] * Dt - expected) <= 0.15f,
                    arrival[lane] + " ticks");
            }

            var barrierMap = new MapData(30, 30);
            barrierMap.FillRect(8, 0, 8, 29, TerrainType.WaterDeep, 0);
            var barrier = GameplaySim.Flat(30, 30, 1234u, 1, table, barrierMap);
            var probe = SpawnTerrainProbe(barrier, LocomotionClass.Hover, 5.5f, 5.5f, 150f);
            barrier.Order(probe, UnitOrder.Move, 15.5f, 5.5f);
            TrackedUnit blocked = barrier.Pose(probe);
            Check("a single large Move step cannot cross a one-cell deep-water barrier",
                blocked.x < 8f, "x=" + blocked.x.ToString("F2"));
            barrierMap.SetCell(8, 5, TerrainType.Water1m, 0);
            barrier.Step();
            blocked = barrier.Pose(probe);
            Check("shallow water admits the same Move step", blocked.x > 9f, "x=" + blocked.x.ToString("F2"));
        }

        static int SpawnTerrainProbe(GameplaySim sim, LocomotionClass locomotion,
            float x, float z, float topSpeed)
        {
            var yaw = MathF.PI / 2f;
            return sim.Spawn(new SpawnArgs
            {
                x = x, z = z, yaw = yaw, hp = 10000, radius = 0.5f, topY = 2f,
                locomotion = locomotion, topSpeed = topSpeed, rotRadS = 10f
            });
        }

        static void ScenarioAccelerationAndBraking(TerrainSpeedTable terrainSpeeds)
        {
            var names = new[] { "Grunt at 5 m/s", "Pulsar Buggy", "Iron Curtain Tank", "Mortar carrier", "Battlestar" };
            var caps = new[] { 5f, 34.72222f, 16.666667f, 18.055556f, 19.444445f };
            var rates = new[] { 2.5f, 9.920635f, 1.1111112f, 2.2569444f, 2.7777777f };
            var brakes = new[] { 8.333333f, 17.36111f, 5.5555553f, 4.513889f, 6.4814816f };
            var budgets = new[] { 1.52f, 34.74f, 25.05f, 36.17f, 29.22f };
            for (var i = 0; i < caps.Length; i++)
            {
                var sim = GameplaySim.Flat(400, 400, 1234u, 64);
                var args = new SpawnArgs
                {
                    x = 30.5f, z = 50.5f, yaw = MathF.PI / 2f, hp = 10000, radius = 0.5f,
                    locomotion = i == 0 ? LocomotionClass.Leg : i == 1 ? LocomotionClass.Wheeled : LocomotionClass.Track,
                    topSpeed = caps[i], forwardAcceleration = rates[i], braking = brakes[i], rotRadS = 10f
                };
                var id = sim.Spawn(args);
                if (sim.View.TryGetSprint(id, out _))
                    sim.world.Step(new[] { new Command(0, 0, CommandKind.SetSprintAutocast, (uint)id) });
                sim.Order(id, UnitOrder.Move, 380.5f, args.z);
                var warmup = (int)Math.Ceiling((caps[i] / rates[i] + 0.5f) / Dt);
                sim.Step(warmup);
                // Cruise over ten ticks: the Simulation registry stores
                // integer centimeters, so a single 0.1 s delta quantizes to
                // 10 cm/s and cannot hold the old 0.01 m/s gate.
                var cruiseStart = sim.Pose(id).x;
                sim.Step(10);
                var cruiseEnd = sim.Pose(id).x;
                sim.Order(id, UnitOrder.Idle);
                sim.Step((int)Math.Ceiling(caps[i] / brakes[i] / Dt) + 1);
                var distance = sim.Pose(id).x - cruiseEnd;
                // Speed is stored as integer mm/s after each 100 ms braking tick.
                var tickBrake = Math.Round(brakes[i] * Dt * 1000) / (Dt * 1000);
                var expected = caps[i] * caps[i] / (2 * tickBrake);
                Check(names[i] + " stops within its budget",
                    Math.Abs((cruiseEnd - cruiseStart) / (10f * Dt) - caps[i]) < 0.02
                        && Math.Abs(distance - expected) < 0.02 && distance <= budgets[i],
                    distance.ToString("F3") + " m");
            }

            var map = new MapData(200, 40);
            var sim2 = GameplaySim.Flat(200, 40, 1234u, 1, terrainSpeeds, map);
            var vehicle = new SpawnArgs
            {
                x = 20.5f, z = 15.5f, yaw = MathF.PI / 2f, hp = 50000, radius = 1f,
                topSpeed = 10f, reverseSpeed = 4f, reverseMoveDistance = 15f,
                forwardAcceleration = 10f, reverseAcceleration = 4f, braking = 20f,
                rotRadS = 1f, locomotion = LocomotionClass.Wheeled
            };
            map.SetCell(20, 15, TerrainType.Rough, 0);
            var car = sim2.Spawn(vehicle);
            sim2.Order(car, UnitOrder.Move, 100.5f, vehicle.z);
            TrackedUnit position = sim2.Pose(car);
            Check("rough-terrain launch scales forward acceleration",
                Math.Abs(position.x - vehicle.x - 0.5f * 6.4f * Dt * Dt) < 0.005f,
                (position.x - vehicle.x).ToString("F6") + " m");
            sim2.Step(14);
            position = sim2.Pose(car);
            var roughStart = position.x;
            map.SetCell((int)roughStart, 15, TerrainType.Rough, 0);
            sim2.Step();
            position = sim2.Pose(car);
            Check("entering rough ground brakes instead of jumping to the cap",
                Math.Abs((position.x - roughStart) - (10f * Dt - 10f * Dt * Dt)) < 0.0001f,
                (position.x - roughStart).ToString("F6") + " m");
            map.SetCell((int)roughStart, 15, TerrainType.Even, 0);

            var reverseStart = position.x;
            var destination = reverseStart - 8f;
            sim2.Order(car, UnitOrder.Move, destination, vehicle.z);
            sim2.Step();
            position = sim2.Pose(car);
            var firstReverseTick = position.x;
            var turned = false;
            var previous = firstReverseTick;
            var peak = previous;
            for (var tick = 0; tick < 210 && sim2.View.GetOrder(car) != UnitOrder.HoldFire; tick++)
            {
                sim2.Step();
                position = sim2.Pose(car);
                peak = Math.Max(peak, position.x);
                turned |= position.x < previous;
                previous = position.x;
            }
            Check("reverse brakes to zero before backing up and stops inside the arrival radius",
                firstReverseTick > reverseStart && turned && peak - reverseStart < 2.6f
                    && Math.Abs(position.x - destination) <= Sim.Core.Simulation.GameplayUnits.ArrivalM
                    && sim2.View.GetOrder(car) == UnitOrder.HoldFire,
                "braking travel " + (peak - reverseStart).ToString("F3") + " m");
        }

        static void ScenarioMoveArrival()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0);
            sim.Order(id, UnitOrder.Move, 55f + Sim.Core.Simulation.GameplayUnits.ArrivalM - 0.25f, 55f);
            Check("Move completes inside the arrival radius",
                sim.View.GetOrder(id) == UnitOrder.HoldFire && sim.Pose(id).x == 55f,
                "inside threshold holds position");
            sim.Order(id, UnitOrder.Move, 55f + Sim.Core.Simulation.GameplayUnits.ArrivalM + 0.25f, 55f);
            Check("Move takes a step outside the arrival radius",
                sim.View.GetOrder(id) == UnitOrder.Move && sim.Pose(id).x > 55f,
                "outside threshold moves");
        }

        static void ScenarioPriorityMove()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0, OrderTestWeapon());
            var enemy = SpawnTank(sim, 85f, 55f, 1);
            sim.Order(id, UnitOrder.HoldFire);
            sim.Order(enemy, UnitOrder.HoldFire);
            sim.Order(id, UnitOrder.PriorityMove, 175f, 55f);
            Check("Priority Move fires and keeps moving",
                sim.View.GetOrder(id) == UnitOrder.PriorityMove && sim.Pose(id).x > 55f
                && sim.View.FiredShots.Count == 1, "enemy within 50 m");
        }

        static void ScenarioAttackMoveResume()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0, OrderTestWeapon());
            var near = SpawnTank(sim, 95f, 55f, 1);
            // Second enemy staged at the old teleport spot: outside weapon
            // range but inside the resume hysteresis, reached by standing
            // order instead of a tracker teleport (unavailable on the
            // Simulation path). Killed first so the hold can be observed.
            var far = SpawnTank(sim, 107.5f, 55f, 1);
            sim.Order(near, UnitOrder.HoldFire);
            sim.Order(far, UnitOrder.HoldFire);
            sim.Order(id, UnitOrder.AttackMove, 175f, 55f);
            Check("Attack Move stops and fires on contact",
                sim.View.GetOrderState(id).holding && sim.Pose(id).x == 55f
                && sim.View.FiredShots.Count == 1, "enemy at 40 m");

            sim.Damage(near, 1000000);
            sim.Step();
            Check("Attack Move resumes when its primary loses the last in-range target",
                !sim.View.GetOrderState(id).holding && sim.Pose(id).x >= 55f
                && sim.View.FiredShots.Count == 0, "enemy outside weapon range, inside hysteresis");

            sim.Order(far, UnitOrder.Move, 200f, 55f);
            var resumed = false;
            for (var tick = 0; tick < 60 && !resumed; tick++)
            {
                sim.Step();
                resumed = !sim.View.GetOrderState(id).holding;
            }
            Check("Attack Move resumes past the margin",
                resumed && sim.Pose(id).x > 55f
                && sim.View.GetOrder(id) == UnitOrder.AttackMove, "original destination retained");
        }

        static void ScenarioChaseTargetDeath()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0, OrderTestWeapon());
            var enemy = SpawnTank(sim, 125f, 55f, 1);
            sim.Order(enemy, UnitOrder.HoldFire);
            sim.Order(id, UnitOrder.Chase, target: enemy);
            sim.Order(id, UnitOrder.Move, 175f, 55f, queue: true);
            Check("Chase advances toward an out-of-range target",
                sim.Pose(id).x > 55f && sim.View.FiredShots.Count == 0, "enemy starts at 70 m");

            // The enemy walks into hold range: tracker teleports are
            // unavailable on the Simulation path, so the range closes by
            // order. Poll for the first holding, firing tick.
            sim.Order(enemy, UnitOrder.Move, 85f, 55f);
            var held = false;
            for (var tick = 0; tick < 60 && !held; tick++)
            {
                var x = sim.Pose(id).x;
                sim.Step();
                held = sim.Pose(id).x == x && sim.View.FiredShots.Count == 1;
            }
            Check("Chase holds and fires within its hold distance", held, "enemy walked inside 45 m");

            sim.Damage(enemy, 1000000);
            sim.Step();
            Check("Chase advances the queue when its target dies",
                sim.View.GetOrder(id) == UnitOrder.Move && sim.View.GetOrderState(id).destX == 175f,
                "next queued destination becomes active");
        }

        static void ScenarioAttackGroundOverride()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0, OrderTestWeapon());
            var enemy = SpawnTank(sim, 55f, 75f, 1);
            sim.Order(enemy, UnitOrder.HoldFire);
            sim.Order(id, UnitOrder.Chase, target: enemy);
            sim.Order(id, UnitOrder.Move, 175f, 55f, queue: true);
            sim.Order(id, UnitOrder.AttackGround, 125f, 55f);
            Check("Attack Ground overrides the chase and approaches range",
                sim.View.GetOrder(id) == UnitOrder.AttackGround && sim.Pose(id).x > 55f
                && sim.View.FiredShots.Count == 0 && sim.View.CopyQueue(id, new OrderState[1]) == 0,
                "fresh ground order clears queued move");

            sim.Order(id, UnitOrder.AttackGround, 85f, 55f);
            var x = sim.Pose(id).x;
            sim.Step();
            var shots = sim.View.FiredShots;
            Check("Attack Ground fires at the point instead of the nearer enemy",
                sim.Pose(id).x == x && shots.Count == 1 && shots[0].dx > 0.99f
                && Math.Abs(shots[0].dz) < 0.01f, "eastward ground point, enemy north");
        }

        static void ScenarioIdleAndHoldFire()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var id = SpawnTank(sim, 55f, 55f, 0, OrderTestWeapon());
            var enemy = SpawnTank(sim, 85f, 55f, 1);
            sim.Order(enemy, UnitOrder.HoldFire);
            sim.Order(id, UnitOrder.Idle);
            sim.Step(4 * SimMath.TickRate - 2);
            Check("Idle waits until its scheduled check", sim.firedTotal == 1,
                "no additional shots between ticks 1 and 41");
            sim.Step();
            Check("Idle fires without advancing",
                sim.View.GetOrder(id) == UnitOrder.Idle && sim.Pose(id).x == 55f
                && sim.View.FiredShots.Count == 1, "in-range enemy");

            sim.Order(id, UnitOrder.HoldFire);
            var firedBefore = sim.firedTotal;
            sim.Step(30);
            Check("Hold Fire holds and suppresses fire after cooldown",
                sim.View.GetOrder(id) == UnitOrder.HoldFire && sim.Pose(id).x == 55f
                && sim.firedTotal == firedBefore, "open ground, same in-range enemy");
        }

        static void ScenarioMortarMobility()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var spawn = new SpawnArgs
            {
                x = 55f, z = 55f, hp = 82000, radius = 2.5f, topY = 2f,
                topSpeed = 18.055556f, reverseSpeed = 2.5f, reverseMoveDistance = 15f,
                rotRadS = 48f * MathF.PI / 180f, turnRadius = 0f,
                domain = DirectFireDomain.Vehicle, slots = new SlotArgs[0]
            };
            var id = sim.Spawn(spawn);
            sim.Order(id, UnitOrder.Move, 55f, 45f);
            sim.Step(9);
            TrackedUnit unit = sim.Pose(id);
            Check("carrier backs up slowly without changing facing",
                Math.Abs(unit.yaw) < 0.001f && Math.Abs(unit.z - 52.5f) < 0.05f,
                "z=" + unit.z.ToString("F2") + ", yaw=" + unit.yaw.ToString("F2"));

            sim.Order(id, UnitOrder.Move, 95f, unit.z);
            TrackedUnit after = sim.Pose(id);
            Check("carrier pivots without translating before a forward move",
                Math.Abs(after.x - 55f) < 0.01f && after.yaw > 0f,
                "x=" + after.x.ToString("F2") + ", yaw=" + after.yaw.ToString("F2"));
        }

        static void ScenarioMortarBrowning()
        {
            foreach (var front in new[] { true, false })
            {
                var sim = GameplaySim.Flat(400, 400, 1234u, 64);
                sim.Spawn(new SpawnArgs
                {
                    x = 55f, z = 55f, hp = 82000, radius = 2.5f, topY = 2f,
                    domain = DirectFireDomain.Vehicle,
                    slots = new[] { new SlotArgs(), new SlotArgs
                    {
                        damage = 13333, period = 0.75f, maxRange = 500f,
                        traverseHalfRad = 15f * MathF.PI / 180f,
                        traverseRadS = 90f * MathF.PI / 180f, muzzleForwardM = 2.5f
                    } }
                });
                var enemy = SpawnInf(sim, front ? 55f : 95f, front ? 95f : 55f, 1);
                // The single order tick is the whole scenario: Idle auto-fire
                // answers on it, so the assertion reads that tick's shots.
                sim.Order(enemy, UnitOrder.HoldFire);
                var shots = sim.View.FiredShots;
                Check(front ? "Browning fires from the front muzzle" : "Browning holds outside its traverse",
                    front ? shots.Count == 1 && Math.Abs(shots[0].oz - 57.5f) < 0.001f : shots.Count == 0,
                    "shots=" + shots.Count);
            }
        }

        static void ScenarioTankCannonTraverse()
        {
            foreach (var bearing in new[] { -1f, 1f })
            {
                var sim = GameplaySim.Flat(400, 400, 1234u, 64);
                const float x = 150.5f;
                const float z = 150.5f;
                var id = sim.Spawn(new SpawnArgs
                {
                    x = x, z = z, hp = 180000, radius = 3f, topY = 3f,
                    domain = DirectFireDomain.Vehicle, locomotion = LocomotionClass.Track,
                    rotRadS = 0f,
                    slots = new[] { new SlotArgs
                    {
                        damage = 132000, period = 8f, maxRange = 4000f,
                        traverseHalfRad = MathF.PI, traverseRadS = MathF.PI / 6f
                    } }
                });
                sim.Order(id, UnitOrder.AttackGround, x + bearing * 50f, z);
                var firedAt = 0f;
                for (var i = 0; i < 110 && firedAt == 0f; i++)
                {
                    sim.Step();
                    if (sim.View.FiredShots.Count > 0)
                        firedAt = sim.Clock;
                }
                var hullYaw = sim.Pose(id).yaw;
                var turretYaw = sim.View.VisualMountYaw(id, 0, hullYaw);
                Check("tank cannon traverses " + (bearing < 0f ? "left" : "right") + " without hull rotation",
                    firedAt >= 2.93f && firedAt <= 3.01f && Math.Abs(hullYaw) < 0.0001f
                        && Math.Abs(turretYaw - bearing * MathF.PI / 2f) <= Sim.Core.Simulation.GameplayUnits.AimEpsilonRad,
                    "first fire " + firedAt.ToString("F2") + "s, turret yaw " + turretYaw.ToString("F3"));
            }
        }

        static void ScenarioIndependentMounts()
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var fixedGun = new SlotArgs { damage = 150000, period = 8f, maxRange = 500f };
            var browning = new SlotArgs
            {
                damage = 10000, period = 1f, maxRange = 500f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 2.1f,
                limitElevation = true, minElevationRad = -0.785f,
                maxElevationRad = 1.57f, elevationRadS = 2.4f
            };
            var id = SpawnTank(sim, 50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.Order(id, UnitOrder.AttackGround, 50.5f, 70.5f);
            var sawSecondaryOnly = false;
            var sawIndependentVisualAim = false;
            for (var i = 0; i < 35; i++)
            {
                sim.Step();
                var shots = sim.View.FiredShots;
                if (shots.Count == 1 && shots[0].damage == browning.damage)
                {
                    sawSecondaryOnly = true;
                    var pose = sim.Pose(id);
                    var hullTurn = pose.yaw + 0.6f;
                    var primaryYaw = sim.View.VisualMountYaw(id, 0, hullTurn);
                    var secondaryYaw = sim.View.VisualMountYaw(id, 1, pose.yaw);
                    var secondaryAfterHullTurn = sim.View.VisualMountYaw(id, 1, hullTurn);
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

            sim = GameplaySim.Flat(400, 400, 1234u, 64);
            fixedGun.limitElevation = true;
            fixedGun.minElevationRad = 0f;
            fixedGun.maxElevationRad = 0.5f;
            fixedGun.elevationRadS = 2f;
            id = SpawnTank(sim, 50.5f, 50.5f, 0, new[] { fixedGun, browning });
            sim.Order(id, UnitOrder.AttackGround, 65.5f, 50.5f);
            var sawSecondary = false;
            var sawPrimary = false;
            for (var i = 0; i < 20; i++)
            {
                sim.Step();
                foreach (var shot in sim.View.FiredShots)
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
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var shooter = SpawnInf(sim, 50.5f, 50.5f, 0, weaponId, damage: 6000);
            var target = SpawnInf(sim, 55.5f, 50.5f, 1, 0, 17);
            sim.Order(target, UnitOrder.HoldFire);
            sim.Order(shooter, UnitOrder.Chase, target: target);
            for (var i = 0; i < 60 && sim.firedTotal == 0; i++)
                sim.Step();
            return (10000L - sim.View.HP(target)) / 1000f;
        }

        static FiredShot FireFromMount(float movingSigma, float speedReduction, bool moving,
            out float continuedTravel, float? accuracy = null, float movingAccuracyReduction = 0f)
        {
            var sim = GameplaySim.Flat(400, 400, 1234u, 64);
            var mount = new SlotArgs
            {
                damage = 1000, period = 2f, maxRange = 200f,
                traverseHalfRad = (float)Math.PI, traverseRadS = 100f,
                accuracy1m2At500M = accuracy, movingAccuracyReduction = movingAccuracyReduction,
                movingSigmaIncrease = movingSigma, firingSpeedReduction = speedReduction
            };
            var shooter = SpawnTank(sim, 50.5f, 50.5f, 0, new[] { mount });
            var target = SpawnTank(sim, 150.5f, 50.5f, 1);
            // Silence both guns first: every Order steps the world, and the
            // spawn-default Idle would fire a stationary shot during setup.
            sim.Order(shooter, UnitOrder.HoldFire);
            sim.Order(target, UnitOrder.HoldFire);
            if (moving)
                sim.Order(shooter, UnitOrder.PriorityMove, 250.5f, 50.5f);
            else
                sim.Order(shooter, UnitOrder.AttackGround, 150.5f, 50.5f);
            var first = default(FiredShot);
            var haveFirst = false;
            if (sim.View.FiredShots.Count > 0)
            {
                first = sim.View.FiredShots[0];
                haveFirst = true;
            }
            for (var i = 0; i < 120 && !haveFirst; i++)
            {
                sim.Step();
                if (sim.View.FiredShots.Count > 0)
                {
                    first = sim.View.FiredShots[0];
                    haveFirst = true;
                }
            }
            if (!haveFirst)
            {
                continuedTravel = 0f;
                return default(FiredShot);
            }
            var shot = first;
            sim.Step(12);
            TrackedUnit unit = sim.Pose(shooter);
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
            var movingAuthored = FireFromMount(0f, 0f, true, out unused, 1f, 0.4f);
            var movingEquivalent = FireFromMount(DirectAim.SigmaFromAccuracy(0.6f), 0f, true, out unused);
            Check("authored moving accuracy matches pre-calibrated spread", movingAuthored.damage > 0L
                && movingAuthored.dx == movingEquivalent.dx && movingAuthored.dy == movingEquivalent.dy
                && movingAuthored.dz == movingEquivalent.dz && movingAuthored.dz != free.dz,
                "same seed, 100% stationary accuracy and 40% moving reduction");
        }

        static void ScenarioWeaponProtection()
        {
            var pulse = DamageFromWeapon(17);
            var other = DamageFromWeapon(19);
            Check("protection applies only to the matching weapon", Math.Abs(other - pulse - 1f) < 0.01f,
                "protected vs other: " + pulse.ToString("F2") + " / " + other.ToString("F2"));
        }

        static void ScenarioQueuedLegsRunInOrder()
        {
            Console.WriteLine("A: three queued legs run in order");
            GameplaySim sim = GameplaySim.Flat(400, 400, 1234u, 64);
            int id = SpawnInf(sim, 50.5f, 50.5f, 0);
            sim.Order(id, UnitOrder.Move, 150.5f, 50.5f);
            sim.Order(id, UnitOrder.Move, 150.5f, 150.5f, queue: true);
            sim.Order(id, UnitOrder.Move, 50.5f, 150.5f, queue: true);
            Check("two legs queued", sim.View.QueuedCount(id) == 2, "count=" + sim.View.QueuedCount(id));
            float nearFirst = 999f;
            float nearSecond = 999f;
            float t = 0f;
            while (t < 400f && sim.View.GetOrder(id) != UnitOrder.HoldFire)
            {
                sim.Step();
                t += Dt;
                float d1 = DistTo(sim, id, 150.5f, 50.5f);
                if (d1 < nearFirst)
                    nearFirst = d1;
                float d2 = DistTo(sim, id, 150.5f, 150.5f);
                if (d2 < nearSecond)
                    nearSecond = d2;
            }
            Check("queue drains to Hold Fire", sim.View.GetOrder(id) == UnitOrder.HoldFire, "t=" + t.ToString("F1") + "s");
            Check("first leg visited (<3m)", nearFirst < 3f, nearFirst.ToString("F2") + "m");
            Check("second leg visited (<3m)", nearSecond < 3f, nearSecond.ToString("F2") + "m");
            Check("ends at final dest (<2.5m)", DistTo(sim, id, 50.5f, 150.5f) < 2.5f,
                DistTo(sim, id, 50.5f, 150.5f).ToString("F2") + "m");
        }

        static void ScenarioQueueFromIdleIssuesAtOnce()
        {
            Console.WriteLine("B: queue from Idle issues immediately");
            GameplaySim sim = GameplaySim.Flat(400, 400, 1234u, 64);
            int id = SpawnInf(sim, 50.5f, 50.5f, 0);
            sim.Order(id, UnitOrder.Move, 150.5f, 50.5f, queue: true);
            Check("order is Move at once", sim.View.GetOrder(id) == UnitOrder.Move, sim.View.GetOrder(id).ToString());
            Check("nothing queued", sim.View.QueuedCount(id) == 0, "count=" + sim.View.QueuedCount(id));
        }

        static void ScenarioStopClearsQueue()
        {
            Console.WriteLine("C: Stop clears the queue and holds");
            GameplaySim sim = GameplaySim.Flat(400, 400, 1234u, 64);
            int id = SpawnInf(sim, 50.5f, 50.5f, 0);
            sim.Order(id, UnitOrder.Move, 150.5f, 50.5f);
            sim.Order(id, UnitOrder.Move, 150.5f, 150.5f, queue: true);
            sim.Order(id, UnitOrder.Move, 50.5f, 150.5f, queue: true);
            sim.Order(id, UnitOrder.Idle);
            Check("order is Idle", sim.View.GetOrder(id) == UnitOrder.Idle, sim.View.GetOrder(id).ToString());
            Check("queue empty", sim.View.QueuedCount(id) == 0, "count=" + sim.View.QueuedCount(id));
            TrackedUnit start = sim.Pose(id);
            float t = 0f;
            float drift = 0f;
            while (t < 3f)
            {
                sim.Step();
                t += Dt;
                float d = DistTo(sim, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("holds position (<1m)", drift < 1f, drift.ToString("F2") + "m");
        }

        static void ScenarioHoldFire()
        {
            Console.WriteLine("D: hold fire faces the enemy, never shoots");
            GameplaySim sim = GameplaySim.Flat(400, 400, 1234u, 64);
            int id = SpawnInf(sim, 100.5f, 100.5f, 0);
            int tank = SpawnTank(sim, 150f, 100f, 1);
            // Silence the watcher first: every Order steps the world, and
            // the spawn-default Idle would fire during the enemy's order.
            sim.Order(id, UnitOrder.HoldFire);
            sim.Order(tank, UnitOrder.Idle);
            TrackedUnit start = sim.Pose(id);
            float t = 0f;
            float drift = 0f;
            while (t < 6f)
            {
                sim.Step();
                t += Dt;
                float d = DistTo(sim, id, start.x, start.z);
                if (d > drift)
                    drift = d;
            }
            Check("never fires", sim.firedTotal == 0, sim.firedTotal + " shots");
            Check("never moves (<0.5m)", drift < 0.5f, drift.ToString("F2") + "m");
            Check("order still HoldFire", sim.View.GetOrder(id) == UnitOrder.HoldFire, sim.View.GetOrder(id).ToString());
            TrackedUnit u = sim.Pose(id);
            TrackedUnit e = sim.Pose(tank);
            float err = WrapPi((float)Math.Atan2(e.x - u.x, e.z - u.z) - u.yaw);
            if (err < 0f)
                err = -err;
            Check("faces the enemy (<0.2rad)", err < 0.2f, err.ToString("F3") + "rad");
        }
    }
}
