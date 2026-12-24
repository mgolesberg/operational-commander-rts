using System.Collections.Generic;
using Sim.Core;
using UnityEngine;

namespace OCP
{
    internal sealed class DemoScenarioScript
    {
        const int LogSize = 8;
        readonly ScenarioBootstrap scene;
        readonly List<int> trenchIds = new List<int>();
        int assaultSpawns;
        readonly List<(int Id, int Side, DirectFireDomain Domain)> livingUnits =
            new List<(int, int, DirectFireDomain)>();
        readonly string[] log = new string[LogSize];
        int logCount;
        int redBuggy = -1;
        bool pingFlip;
        CombatTestPlan combat;
        int site;
        bool follow = true;
        RtsCamera testCamera;
        float firstShot = -1;
        static readonly string[] SiteNames = { "Grenade", "81 mm mortar", "155 mm shell", "500 lb bomb" };
        static readonly string[] TargetNames = { "Grunt", "Buggy", "Carrier", "Tank" };
        float clock;
        int trenchTank = -1;
        bool trenchEngaged;
        float trenchWaitUntil = -1f;

        Unit[] units => scene.Presentation.Units;
        IGameplayOrderView Sim => scene.Match.Orders;
        internal int KilledFriendlyInfantry { get; private set; }
        internal int KilledFriendlyVehicles { get; private set; }
        internal int KilledEnemyInfantry { get; private set; }
        internal int KilledEnemyVehicles { get; private set; }
        internal long LastDeathProcessing { get; private set; }

        internal DemoScenarioScript(ScenarioBootstrap scene)
        {
            this.scene = scene;
            PushLog("Orders demo start -- seed " + scene.seed);
        }

        internal void Tick(float time)
        {
            clock = time;
            if (scene.scenario == ScenarioBootstrap.DemoScenario.Witness)
                TickWitness();
            bool measure = scene.Match.IsRecordingTickTimings;
            long start = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            CountDeaths();
            if (measure) LastDeathProcessing = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            if (combat != null)
            {
                if (firstShot < 0 && Sim.FiredShots.Count > 0) firstShot = time;
                if (follow && testCamera != null && site < 3 && time >= CombatTestPlan.ImpactSeconds(site) + 4)
                    ShowSite(site + 1);
                return;
            }
            PingPongRedBuggy();
            if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
                TickTrenchRat();
        }

        internal void RegisterUnit(int id, int side, DirectFireDomain domain) =>
            livingUnits.Add((id, side, domain));

        void CountDeaths()
        {
            for (int i = 0; i < livingUnits.Count; )
            {
                var unit = livingUnits[i];
                if (Sim.IsAlive(unit.Id))
                {
                    i++;
                    continue;
                }
                livingUnits.RemoveAt(i);
                if (unit.Side == scene.playerSide)
                {
                    if (unit.Domain == DirectFireDomain.Infantry) KilledFriendlyInfantry++;
                    else KilledFriendlyVehicles++;
                }
                else
                {
                    if (unit.Domain == DirectFireDomain.Infantry) KilledEnemyInfantry++;
                    else KilledEnemyVehicles++;
                }
                PushLog($"Unit {unit.Id} destroyed at {clock:F1}s");
            }
        }

        internal void SpawnForces()
        {
            if (scene.scenario == ScenarioBootstrap.DemoScenario.WoundStatus)
            {
                // Seed 1234 rolls On Fire, Weapon Broken, Lucky and an empty result in order.
                for (int i = 0; i < 5; i++)
                    scene.SpawnUnit(scene.infantryDef, scene.playerSide, 192f + i * 4f, 200f,
                        initialHealth: i < 4 ? (int?)(scene.infantryDef.health / 5) : null, initialYaw: 0f);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.InfantrySprint)
            {
                scene.SpawnUnit(scene.infantryDef, scene.playerSide, 190f, 180f, initialYaw: 0f);
                scene.SpawnUnit(scene.infantryDef, scene.playerSide, 210f, 180f, initialYaw: 0f);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.StrategicSymbols)
            {
                int friendlyTank = scene.SpawnUnit(scene.tankDef, scene.playerSide, 182f, 200f);
                int aircraft = scene.SpawnUnit(scene.santiagoDef, 1 - scene.playerSide, 218f, 200f,
                    initialAltitudeM: 30f);
                scene.Match.IssueOrder(friendlyTank, UnitOrder.HoldFire);
                scene.Match.IssueOrder(aircraft, UnitOrder.HoldFire);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.BigBrother)
            {
                scene.SpawnUnit(scene.bigBrotherDef, scene.playerSide, 200f, 200f, initialYaw: Mathf.PI);
                scene.SpawnUnit(scene.buggyDef, scene.playerSide, 206f, 203f);
                scene.SpawnUnit(scene.infantryDef, scene.playerSide, 196f, 200f);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.TankDuel)
            {
                for (int lane = -1; lane <= 1; lane += 2)
                {
                    float z = 200f + lane * 12f;
                    scene.SpawnUnit(scene.tankDef, scene.playerSide, 156f, z, initialYaw: Mathf.PI / 2);
                    scene.SpawnUnit(scene.battlestarDef, 1 - scene.playerSide, 244f, z, initialYaw: -Mathf.PI / 2);
                }
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.Witness)
            {
                SpawnWitness();
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.WitnessSovereigns)
            {
                SpawnWitnessSovereigns();
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.InfantryAmbush)
            {
                combat = new CombatTestPlan(scene.Match);
                combat.StartAmbush(scene.gameObject.scene.name, (tank, x, z, yaw) => scene.SpawnUnit(tank ? scene.tankDef : scene.infantryDef,
                    tank ? scene.playerSide : 1 - scene.playerSide, x, z, initialYaw: yaw));
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.GroundburstTest)
            {
                combat = new CombatTestPlan(scene.Match);
                testCamera = Camera.main.GetComponent<RtsCamera>();
                var defs = new[] { scene.infantryDef, scene.buggyDef, scene.mortarDef, scene.tankDef };
                combat.StartRange(scene.World, (kind, x, z) => scene.SpawnUnit(defs[kind], scene.playerSide, x, z),
                    index => IndirectBattery.SettingsFor(scene.testBursts[index]));
                ShowSite(0);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
            {
                SpawnCrucibleAssault();
                return;
            }
            if (ScenarioBootstrap.IsCrucible(scene.scenario))
            {
                bool small = scene.scenario == ScenarioBootstrap.DemoScenario.CrucibleSmall;
                CrucibleBattle.Deploy(scene.seed, scene.playerSide, (kind, side, x, z) =>
                {
                    var def = kind switch
                    {
                        CrucibleBattle.UnitKind.Infantry => scene.infantryDef,
                        CrucibleBattle.UnitKind.BigBrother => scene.bigBrotherDef,
                        CrucibleBattle.UnitKind.Buggy => scene.buggyDef,
                        CrucibleBattle.UnitKind.IronCurtain => scene.tankDef,
                        CrucibleBattle.UnitKind.Mortar => scene.mortarDef,
                        CrucibleBattle.UnitKind.Sovereign => scene.sovereignDef,
                        CrucibleBattle.UnitKind.Battlestar => scene.battlestarDef,
                        _ => throw new System.ArgumentOutOfRangeException(nameof(kind))
                    };
                    float yaw = Mathf.Atan2(CrucibleBattle.Center - x, CrucibleBattle.Center - z);
                    // Small Crucible holds Idle, so both sides' artillery
                    // (mortars and Sovereigns) starts on Fire at Will at 100%
                    // range. Everything else keeps ExplicitOnly/75%.
                    bool artillery = small && (kind == CrucibleBattle.UnitKind.Mortar ||
                        kind == CrucibleBattle.UnitKind.Sovereign);
                    int id = scene.SpawnUnit(def, side, x, z, initialYaw: yaw,
                        engageMode: artillery ? EngageMode.AnyTarget : (EngageMode?)null,
                        autoEngageDistance: artillery ? AutoEngageDistance.Full : default);
                    if (!small)
                        scene.Match.IssueOrder(id, UnitOrder.AttackMove, CrucibleBattle.Center, CrucibleBattle.Center);
                }, divisor: small ? CrucibleBattle.SmallDivisor : 1);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.Gettysburg)
            {
                SpawnFriendlyProbe();
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.Transport)
            {
                scene.SpawnUnit(scene.buggyDef, scene.playerSide, 137f, 192f);
                var fixture = scene.SpawnUnit(scene.buggyDef, scene.playerSide, 137f, 208f, interiorFixture: true);
                units[fixture].gameObject.name = "Interior transport fixture";
                for (var i = 0; i < 6; i++)
                    scene.SpawnUnit(scene.infantryDef, scene.playerSide, 150f + i * 2f, 200f);
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.MortarRange)
            {
                var mortar = scene.SpawnUnit(scene.mortarDef, scene.playerSide, 25f, 200f);
                units[mortar].selected = true;
                scene.Match.IssueOrder(mortar, UnitOrder.HoldFire);
                var enemySide = 1 - scene.playerSide;
                foreach (var x in new[] { 95.5f, 185.5f, 325.5f })
                {
                    var infantry = scene.SpawnUnit(scene.infantryDef, enemySide, x, 157.5f);
                    var buggy = scene.SpawnUnit(scene.buggyDef, enemySide, x, 242.5f);
                    scene.Match.IssueOrder(infantry, UnitOrder.HoldFire);
                    scene.Match.IssueOrder(buggy, UnitOrder.HoldFire);
                }
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.BuggyVsInfantry)
            {
                SpawnBuggyVsInfantry();
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
            {
                SpawnTrenchRat();
                return;
            }
            if (scene.scenario == ScenarioBootstrap.DemoScenario.OrderQueue)
            {
                SpawnOrderQueue();
                return;
            }
            // Blue assault group: attack-move across the reds.
            for (var i = 0; i < 4; i++)
            {
                var id = scene.SpawnUnit(scene.infantryDef, 0, 80f, 170f + i * 20f);
                scene.Match.IssueOrder(id, UnitOrder.AttackMove, 330f, 200f);
            }
            // Blue flankers: priority past the fight.
            var f1 = scene.SpawnUnit(scene.infantryDef, 0, 80f, 120f);
            scene.Match.IssueOrder(f1, UnitOrder.PriorityMove, 330f, 120f);
            var f2 = scene.SpawnUnit(scene.infantryDef, 0, 80f, 280f);
            scene.Match.IssueOrder(f2, UnitOrder.PriorityMove, 330f, 280f);
            // Blue specialists.
            var tank = scene.SpawnUnit(scene.tankDef, 0, 120f, 200f);
            scene.Match.IssueOrder(tank, UnitOrder.Idle);
            var holder = scene.SpawnUnit(scene.infantryDef, 0, 120f, 160f);
            scene.Match.IssueOrder(holder, UnitOrder.HoldFire);
            var gunner = scene.SpawnUnit(scene.infantryDef, 0, 120f, 240f);
            scene.Match.IssueOrder(gunner, UnitOrder.AttackGround, 320f, 200f);
            // Red holders.
            for (var i = 0; i < 4; i++)
            {
                var id = scene.SpawnUnit(scene.infantryDef, 1, 320f, 170f + i * 20f);
                scene.Match.IssueOrder(id, UnitOrder.Idle);
            }
            var redTank = scene.SpawnUnit(scene.tankDef, 1, 360f, 200f);
            scene.Match.IssueOrder(redTank, UnitOrder.Idle);
            redBuggy = scene.SpawnUnit(scene.buggyDef, 1, 340f, 200f);
            scene.Match.IssueOrder(redBuggy, UnitOrder.PriorityMove, 340f, 120f);
            // Blue chaser last (needs the red buggy's id).
            var chaser = scene.SpawnUnit(scene.buggyDef, 0, 100f, 200f);
            scene.Match.IssueOrder(chaser, UnitOrder.Chase, target: redBuggy);
        }

        internal int assistLander = -1;
        internal int launcher = -1;
        internal int gunship = -1, gunTarget = -1, gunSpare = -1;
        bool gunCeased;
        internal readonly int[] sovereignTargets = new int[WitnessSovereignPlan.Lanes.Length];
        internal readonly int[] sovereignAttackers = new int[WitnessSovereignPlan.Lanes.Length];

        // Witness test (F-037) on the Crucible bowl: an aligned Lowest attack run,
        // an idle Witness orbiter, an idle Retribution orbiter, a forced
        // air-contact pair, and an assist-enabled lander that the validation
        // drives through takeoff to raise the rocket plume. Lane geometry is
        // headless-verified on Crucible terrain (seed 1234): the x=5200 lane
        // stalls landings, so the strip runs at x=5300. The scene gives the
        // lander a strip so it can demonstrate the card's takeoff assist.
        void SpawnWitness()
        {
            scene.World.TraceAirDetonations = true;
            var enemy = 1 - scene.playerSide;
            var tank = scene.SpawnUnit(scene.tankDef, enemy, 5000f, 5000f);
            scene.Match.IssueOrder(tank, UnitOrder.HoldFire);
            foreach (var spot in new[] { new Vector2(4950f, 5050f), new Vector2(5050f, 5050f), new Vector2(5000f, 5150f) })
            {
                var extra = scene.SpawnUnit(scene.tankDef, enemy, spot.x, spot.y);
                scene.Match.IssueOrder(extra, UnitOrder.HoldFire);
            }
            var attacker = scene.SpawnUnit(scene.witnessDef, scene.playerSide, 5000f, 4400f, initialYaw: 0f);
            scene.Match.IssueAirPreference(attacker, PreferredHeight.AsLowAsPossible);
            scene.Match.IssueOrder(attacker, UnitOrder.Chase, target: tank);
            // Santiago gun run (F-038): a quad gunship chases one Hold
            // tank while a second Hold spare must survive the scene.
            if (scene.santiagoDef == null)
                throw new System.InvalidOperationException(
                    "Santiago Def is not wired on the ScenarioBootstrap driver. Run OCP/Sync Unit Defs, then OCP/Build Witness Scene, then play the rebuilt Test_Witness.");
            gunship = scene.SpawnUnit(scene.santiagoDef, scene.playerSide, 6400f, 4400f,
                initialYaw: 0f, initialAltitudeM: 250f);
            gunTarget = scene.SpawnUnit(scene.tankDef, enemy, 6400f, 5200f);
            scene.Match.IssueOrder(gunTarget, UnitOrder.HoldFire);
            gunSpare = scene.SpawnUnit(scene.tankDef, enemy, 6000f, 5800f);
            scene.Match.IssueOrder(gunSpare, UnitOrder.HoldFire);
            scene.Match.IssueOrder(gunship, UnitOrder.Chase, target: gunTarget);
            int orbiter = scene.SpawnUnit(scene.witnessDef, scene.playerSide, 4200f, 4200f,
                initialYaw: 0f, initialAltitudeM: 250f);
            scene.Match.IssueAirPreference(orbiter, PreferredHeight.Low);
            scene.SpawnUnit(scene.retributionDef, scene.playerSide, 5800f, 4200f,
                initialYaw: 0f, initialAltitudeM: 1500f);
            scene.SpawnUnit(scene.witnessDef, scene.playerSide, 4600f, 5600f, initialYaw: 0f);
            scene.SpawnUnit(scene.witnessDef, enemy, 4600f, 5602f, initialYaw: 0f);
            var assist = Object.Instantiate(scene.witnessDef);
            assist.takeoffAssist = true;
            assist.minimumLandingDistanceM = 100f;
            assist.minimumTakeoffDistanceM = 120f;
            assistLander = scene.SpawnUnit(assist, scene.playerSide, 5453f, 4530f,
                initialYaw: -Mathf.PI / 8f);
            scene.Match.IssueOrder(assistLander, UnitOrder.Land, 5300f, 4900f);
            launcher = scene.SpawnUnit(scene.witnessDef, scene.playerSide, 5320f, 4700f,
                initialYaw: 0f, startLanded: true);
            scene.Match.IssueOrder(launcher, UnitOrder.HoldFire);
            if (scene.sharkDef == null)
                throw new System.InvalidOperationException(
                    "Shark Def is not wired on the ScenarioBootstrap driver. Run OCP/Sync Unit Defs, then OCP/Build Witness Scene, then play the rebuilt Test_Witness.");
            for (int i = 0; i < WitnessPracticePlan.SharkCount; i++)
            {
                int shark = scene.SpawnUnit(scene.sharkDef, scene.playerSide, WitnessPracticePlan.LaneX(i),
                    WitnessPracticePlan.SharkZ, initialYaw: 0f, initialAltitudeM: WitnessPracticePlan.SharkAltitude);
                scene.Match.IssueOrder(shark, UnitOrder.HoldFire);
            }
            for (int i = 0; i < WitnessPracticePlan.InfantryCount; i++)
            {
                int infantry = scene.SpawnUnit(scene.infantryDef, enemy, WitnessPracticePlan.LaneX(i),
                    WitnessPracticePlan.InfantryZ(i), initialYaw: 0f);
                scene.Match.IssueOrder(infantry, i < WitnessPracticePlan.SharkCount ? UnitOrder.Idle : UnitOrder.HoldFire);
            }
        }

        void SpawnWitnessSovereigns()
        {
            int enemy = 1 - scene.playerSide;
            WitnessSovereignPlan.Deploy(scene.Match,
                lane => scene.SpawnUnit(scene.sovereignDef, enemy, lane.TargetX, lane.TargetZ, initialYaw: Mathf.PI),
                lane => scene.SpawnUnit(lane.Retribution ? scene.retributionDef : scene.witnessDef,
                    scene.playerSide, lane.StartX, lane.StartZ, initialYaw: lane.Yaw,
                    startLanded: lane.StartsLanded, initialAltitudeM: lane.Altitude),
                sovereignTargets, sovereignAttackers);
        }

        // Trench Rat test: 5 infantry start on the trench floor with an
        // enemy tank 300m north facing the trench on Idle. After 5s on Hold
        // Fire the infantry go Idle and rise until 36 cm clears the north lip.
        // The south ramp gives players a clear route out for manual orders.
        void SpawnTrenchRat()
        {
            var enemy = scene.playerSide == 0 ? 1 : 0;
            trenchTank = scene.SpawnUnit(scene.tankDef, enemy, 350f, 600f, initialYaw: Mathf.PI);
            scene.Match.IssueOrder(trenchTank, UnitOrder.Idle);
            var placed = 0;
            for (var x = 340; x <= 360 && placed < 5; x += 5)
            {
                var floor = FindTrenchFloor(x);
                if (floor < 0)
                    continue;
                var id = scene.SpawnUnit(scene.infantryDef, scene.playerSide, x + 0.5f, floor + 0.5f,
                    initialYaw: 0f);
                trenchIds.Add(id);
                scene.Match.IssueOrder(id, UnitOrder.HoldFire);
                placed++;
            }
        }

        int FindTrenchFloor(int x)
        {
            for (var z = 294; z <= 306; z++)
            {
                if (Mathf.RoundToInt(scene.Terrain.Read(x, z).Elevation) <= -2)
                    return z;
            }
            return -1;
        }

        readonly System.Collections.Generic.Dictionary<int, int> witnessLastHp =
            new System.Collections.Generic.Dictionary<int, int>();

        // Report losses before CountDeaths removes casualties from the roster.
        void TickWitness()
        {
            if (scene.World == null) return;
            // Mirror of the headless Crucible rehearsal: the first hit on
            // the gun target ends the run so the Hold spare is never at risk.
            if (gunship >= 0 && !gunCeased &&
                (!Sim.IsAlive(gunTarget) || Sim.HP(gunTarget) < scene.tankDef.health))
            {
                gunCeased = true;
                scene.Match.IssueOrder(gunship, UnitOrder.HoldFire);
                PushLog("Santiago gun run: target hit, ceasing fire");
            }
            System.Text.StringBuilder report = null;
            foreach (var e in scene.World.AirEvents)
            {
                if (e.kind != AirEventKind.Detonated) continue;
                if (report == null) report = new System.Text.StringBuilder();
                else report.Append(" | ");
                var source = units[e.unitId];
                string airframe = source != null ? source.def.name : "Aircraft";
                report.Append($"{airframe} {e.unitId} detonated at ({e.x:F0}, {e.z:F0})");
                if (e.detonation is { } trace)
                {
                    string contact = trace.contactUnitId >= 0 ? $"Unit {trace.contactUnitId}" : trace.cause.ToString();
                    string timing = float.IsNaN(trace.contactTickFraction) ? "" : $" at tick fraction {trace.contactTickFraction:F3}";
                    string ray = "";
                    if (trace.ray.maxDistMm > 0)
                    {
                        var r = trace.ray;
                        var h = trace.rayResult;
                        string result = trace.rayUnitId < 0 ? "miss"
                            : $"unit {trace.rayUnitId}, rolled {trace.rolledDamageMhp / 1000f:F3} HP, "
                            + $"direct armor {trace.directArmorMhp / 1000f:F3} HP, resolved {trace.resolvedDamageMhp / 1000f:F3} HP, "
                            + $"lost {trace.hpLostMhp / 1000f:F3} HP";
                        ray = $" | ray nose ({r.ox / 1000d:F3}, {r.oy / 1000d:F3}, {r.oz / 1000d:F3}), "
                            + $"reach {r.maxDistMm / 1000d:F3} m, limit {h.LimitMm / 1000d:F3} m, "
                            + $"distance {h.DistanceMm / 1000d:F3} m: {result}";
                    }
                    Debug.Log($"OCP Witness detonation tick {scene.World.Tick} | {airframe} {e.unitId} | "
                        + $"{contact}{timing} | base ({e.x:F3}, {e.y:F3}, {e.z:F3}) | "
                        + $"yaw {e.yaw * Mathf.Rad2Deg:F1}°, pitch {e.pitch * Mathf.Rad2Deg:F1}°, "
                        + $"roll {e.roll * Mathf.Rad2Deg:F1}° | velocity ({e.vx:F2}, {e.vy:F2}, {e.vz:F2}) m/s{ray}");
                }
            }
            if (report != null)
            {
                bool damage = false;
                foreach (var unit in livingUnits)
                {
                    if (unit.Side == scene.playerSide) continue;
                    int now = Sim.HP(unit.Id);
                    int before = witnessLastHp.TryGetValue(unit.Id, out var hp) ? hp : units[unit.Id].def.health;
                    if (before <= now) continue;
                    damage = true;
                    report.Append($" | same-tick HP loss: enemy {unit.Id} lost {(before - now) / 1000f:F2} HP ({now / 1000f:F2} left)");
                }
                if (!damage) report.Append(" | no enemy HP lost this tick");
                PushLog(report.ToString());
            }
            witnessLastHp.Clear();
            foreach (var unit in livingUnits)
                if (unit.Side != scene.playerSide && Sim.IsAlive(unit.Id))
                    witnessLastHp[unit.Id] = Sim.HP(unit.Id);
        }

        void TickTrenchRat()
        {
            if (trenchEngaged || trenchTank < 0)
                return;
            TrackedUnit t;
            if (!Sim.IsAlive(trenchTank) || !Sim.TryGetTrackedUnit(trenchTank, out t))
                return;
            if (trenchWaitUntil < 0f)
            {
                trenchWaitUntil = clock + 5f;
                PushLog("Trench team holding 5s in the trench before rising");
            }
            if (clock < trenchWaitUntil)
                return;
            trenchEngaged = true;
            for (var i = 0; i < trenchIds.Count; i++)
            {
                var id = trenchIds[i];
                if (Sim.IsAlive(id))
                    scene.Match.IssueOrder(id, UnitOrder.Idle);
            }
            PushLog("Trench team rising to firing height, weapons free");
        }

        // Order Queue verification (F-001 + F-002): a blue idle squad
        // west, one silent enemy tank east. Nothing is ordered for the
        // player and nothing shoots back: select blue, queue legs with
        // Shift+M/A/G or shift+right-click, S clears the queue, and
        // walk the attack modes (attack-move, chase, attack-ground)
        // onto the tank on Hold Fire. Camera: F1-F4 recall views, Ctrl+F1-F4
        // stores, I/J/K/L rotates right-handed, ' jumps to selection.
        // Crucible assault: hostile trench lines at 1/3/5 km from the north
        // edge, armor and extra infantry across the north half, Sovereigns on
        // the north rim gated to the north 3.5 km, mortars in the north
        // quarter gated to the north 5.5 km. Everything holds Idle (fire at
        // will); the ceilings are the Sim-side auto-acquisition filter, so
        // explicit player orders still override them.
        void SpawnCrucibleAssault()
        {
            CrucibleAssaultPlan.Deploy(scene.seed, scene.playerSide, record =>
            {
                var def = record.Kind switch
                {
                    CrucibleAssaultPlan.UnitKind.TrenchInfantry => scene.infantryDef,
                    CrucibleAssaultPlan.UnitKind.Infantry => scene.infantryDef,
                    CrucibleAssaultPlan.UnitKind.BigBrother => scene.bigBrotherDef,
                    CrucibleAssaultPlan.UnitKind.Buggy => scene.buggyDef,
                    CrucibleAssaultPlan.UnitKind.IronCurtain => scene.tankDef,
                    CrucibleAssaultPlan.UnitKind.Mortar => scene.mortarDef,
                    CrucibleAssaultPlan.UnitKind.Sovereign => scene.sovereignDef,
                    _ => throw new System.ArgumentOutOfRangeException(nameof(record.Kind))
                };
                int id = scene.SpawnUnit(def, record.Side, record.X, record.Z,
                    initialYaw: record.Yaw, maxTargetZ: record.MaxTargetZ, engageMode: record.EngageModeOverride,
                    autoEngageDistance: record.EngageDistance);
                scene.Match.IssueOrder(id, UnitOrder.Idle);
            });
            PushLog("Crucible assault: trenches held, sovereigns/mortars gated, spawn at the south lip");
        }

        // Player-called spawner for the assault's south lip: drops a friendly
        // unit at the spawn point and walks it 2 km north on quiet move.
        // Air units spawn airborne at their staging altitude and fly the leg.
        internal void SpawnAssaultFriendly(UnitDef def, float altitudeM = 0f)
        {
            float jx = (assaultSpawns % 8) * 4f - 14f;
            float jz = ((assaultSpawns / 8) % 8) * 4f - 14f;
            assaultSpawns++;
            int id = scene.SpawnUnit(def, scene.playerSide,
                CrucibleAssaultPlan.SpawnX + jx, CrucibleAssaultPlan.SpawnZ + jz,
                initialYaw: Mathf.PI, initialAltitudeM: altitudeM);
            scene.Match.IssueOrder(id, UnitOrder.Move, CrucibleAssaultPlan.RallyX, CrucibleAssaultPlan.RallyZ);
            PushLog($"Spawned {def.name} ({id}) at {clock:F1}s, quiet move 2 km north");
        }

        // Friendly-only probe for the large maps: five infantry, a buggy, a
        // tank, and the mortar carrier when the builder assigned its def.
        // Everyone holds position on scene.playerSide; the squad leader starts
        // selected so right-click / A / D / G move the group immediately.
        void SpawnFriendlyProbe()
        {
            var c = scene.mapSize * 0.5f;
            var leader = -1;
            for (var i = 0; i < 5; i++)
            {
                var id = scene.SpawnUnit(scene.infantryDef, scene.playerSide, c - 100f + (i - 2) * 3f, c - 100f);
                scene.Match.IssueOrder(id, UnitOrder.Idle);
                if (i == 0)
                    leader = id;
            }
            var buggy = scene.SpawnUnit(scene.buggyDef, scene.playerSide, c - 90f, c - 90f);
            scene.Match.IssueOrder(buggy, UnitOrder.Idle);
            var tank = scene.SpawnUnit(scene.tankDef, scene.playerSide, c - 110f, c - 90f);
            scene.Match.IssueOrder(tank, UnitOrder.Idle);
            if (scene.mortarDef != null)
            {
                var mortar = scene.SpawnUnit(scene.mortarDef, scene.playerSide, c - 100f, c - 110f);
                scene.Match.IssueOrder(mortar, UnitOrder.Idle);
            }
            if (leader >= 0 && leader < units.Length && units[leader] != null)
                units[leader].selected = true;
            PushLog("Friendly probe -- select units, right-click or A/S/D/F/G to move them");
        }

        void SpawnOrderQueue()
        {
            var enemy = scene.playerSide == 0 ? 1 : 0;
            for (var i = 0; i < 4; i++)
                scene.SpawnUnit(scene.infantryDef, scene.playerSide, 100f, 170f + i * 20f);
            scene.SpawnUnit(scene.buggyDef, scene.playerSide, 100f, 140f);
            var t1 = scene.SpawnUnit(scene.tankDef, enemy, 300f, 200f, initialHealth: int.MaxValue);
            scene.Match.IssueOrder(t1, UnitOrder.HoldFire);
        }

        void SpawnBuggyVsInfantry()
        {
            var cx = scene.mapSize * 0.5f;
            var buggyZ = 100f;
            var buggy = scene.SpawnUnit(scene.buggyDef, scene.playerSide, cx, buggyZ);
            scene.Match.IssueOrder(buggy, UnitOrder.Idle);
            var enemy = scene.playerSide == 0 ? 1 : 0;
            for (var i = 0; i < 40; i++)
            {
                var col = i % 5;
                var row = i / 5;
                var id = scene.SpawnUnit(scene.infantryDef, enemy,
                    cx + (col - 2) * 5f, buggyZ + 800f + (row - 3.5f) * 5f);
                scene.Match.IssueOrder(id, UnitOrder.AttackMove, cx, buggyZ);
            }
        }

        void PingPongRedBuggy()
        {
            if (redBuggy < 0 || !Sim.IsAlive(redBuggy))
                return;
            if (Sim.GetOrder(redBuggy) != UnitOrder.Idle)
                return;
            pingFlip = !pingFlip;
            scene.Match.IssueOrder(redBuggy, UnitOrder.PriorityMove, 340f, pingFlip ? 280f : 120f);
        }

        void PushLog(string line)
        {
            log[logCount % LogSize] = line;
            logCount++;
            Debug.Log("OCP " + line);
        }

        void ShowSite(int index)
        {
            site = index;
            var center = CombatTestPlan.Sites[site];
            testCamera.JumpTo(new Vector3(center.X, 0, center.Z));
        }

        void DrawCombat()
        {
            var previous = GUI.contentColor;
            GUI.contentColor = Color.white;
            bool range = scene.scenario == ScenarioBootstrap.DemoScenario.GroundburstTest;
            var panel = new Rect(10, 10, 338, range ? 246 : 126);
            if (Event.current.type == EventType.MouseDown && panel.Contains(Event.current.mousePosition))
                RtsCamera.suppressEmptyClick = true;
            GUI.Box(panel, GUIContent.none);
            if (range)
            {
                float remaining = CombatTestPlan.ImpactSeconds(site) - clock;
                string status = remaining > 0 ? $"Impact in {remaining:F1}s" : "Impact complete";
                GUI.Label(new Rect(22, 16, 315, 22), $"{site + 1}/4   {SiteNames[site]}    |    {status}");
                GUI.Label(new Rect(22, 41, 90, 20), "HP left");
                for (int col = 0; col < 4; col++)
                {
                    int x = 112 + 58 * col;
                    GUI.Label(new Rect(x, 41, 56, 20), CombatTestPlan.Distances[col] + " m");
                    for (int row = 0; row < 4; row++)
                    {
                        int id = combat.Targets[site, 4 * row + col];
                        int y = 64 + 22 * row;
                        if (col == 0) GUI.Label(new Rect(22, y, 90, 20), TargetNames[row]);
                        GUI.Label(new Rect(x, y, 56, 20), Sim.IsAlive(id) ? (Sim.HP(id) / 1000f).ToString("0.0") : "Out");
                    }
                }
                for (int i = 0; i < 4; i++)
                    if (GUI.Button(new Rect(22 + 42 * i, 164, 38, 28), (i + 1).ToString()))
                    {
                        follow = false;
                        ShowSite(i);
                    }
                if (GUI.Button(new Rect(196, 164, 138, 28), follow ? "Following impacts" : "Follow impacts"))
                {
                    follow = !follow;
                    if (follow) ShowSite(Mathf.Clamp(Mathf.FloorToInt((clock - 1) / 7), 0, 3));
                }
            }
            else
            {
                string state = combat.Released ? "Idle" : "Quiet Move / Hold Fire";
                string shots = firstShot < 0 ? "Waiting for fire" : $"First shot {firstShot:F1}s";
                GUI.Label(new Rect(22, 16, 315, 22), $"Grunt ambush    |    {clock:F1}s    |    {state}");
                GUI.Label(new Rect(22, 41, 315, 22), $"Release at x = {CombatTestPlan.TriggerX} m    |    {shots}");
                GUI.Label(new Rect(22, 62, 315, 22), $"Tank HP   {Sim.HP(combat.Tank) / 1000f:0.0}");
            }
            MatchPresentation.DrawAverageTick(22f, panel.yMax - 44f,
                scene.Match.AverageTickMilliseconds, scene.Match.RollingAverageTickMilliseconds);
            GUI.contentColor = previous;
        }

        internal void Draw()
        {
            if (combat != null)
            {
                DrawCombat();
                return;
            }
            GUI.contentColor = Color.black;
            var y = 10f;
            var title = "Orders demo";
            if (scene.scenario == ScenarioBootstrap.DemoScenario.MortarRange)
            {
                var mount = scene.Battery?.At(0, 0);
                var ammo = mount == null ? "" : " | " + mount.Rounds + "/" + mount.Capacity + " rounds";
                title = "Mortar range | Open, trench, revetment" + ammo;
            }
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.BuggyVsInfantry)
                title = "Buggy vs Grunts";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
                title = "Trench rat";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.CrucibleSmall)
                title = $"The Crucible | {CrucibleBattle.SmallCapacity:N0} units";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
                title = $"Crucible assault | {CrucibleAssaultPlan.HostileTotal:N0} hostiles in trenches";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.Crucible)
                title = "The Crucible | 5 ? 4 km battlefield";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.Gettysburg)
                title = "Gettysburg 1863 terrain (10km, friendlies only)";
            GUI.Label(new Rect(10f, y, 800f, 20f),
                title + " -- t=" + clock.ToString("F1") + "s (A/D/G + click, S stop, F hold fire, RMB smart)");
            y += 22f;
            var pending = OrderInput.PendingLabel();
            if (pending.Length > 0)
            {
                GUI.Label(new Rect(10f, y, 800f, 20f), pending);
                y += 22f;
            }
            if (ScenarioBootstrap.IsCrucible(scene.scenario))
            {
                int friendly = KilledFriendlyInfantry + KilledFriendlyVehicles;
                int enemy = KilledEnemyInfantry + KilledEnemyVehicles;
                GUI.Label(new Rect(10f, y, 800f, 20f), $"Deaths   Your side {friendly:N0}   Enemy {enemy:N0}");
                y += 22f;
            }
            MatchPresentation.DrawAverageTick(10f, y,
                scene.Match.AverageTickMilliseconds, scene.Match.RollingAverageTickMilliseconds);
            y += 44f;
            var blue = 0;
            var red = 0;
            foreach (var unit in livingUnits)
            {
                if (unit.Side == scene.playerSide)
                    blue++;
                else
                    red++;
            }
            GUI.Label(new Rect(10f, y, 800f, 20f),
                "Alive -- blue " + blue + ", red " + red);
            y += 30f;
            if (scene.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
            {
                GUI.Label(new Rect(10f, y, 800f, 20f),
                    "Spawn at the south lip, quiet move 2 km north -- sovereigns gated to 3.5 km, mortars to 5.5 km");
                y += 22f;
                var defs = new[] { scene.infantryDef, scene.buggyDef, scene.tankDef, scene.mortarDef, scene.sovereignDef, scene.battlestarDef };
                var names = new[] { "Spawn Grunt", "Spawn Buggy", "Spawn Tank", "Spawn Sub-Orbital SPG", "Spawn Sovereign", "Spawn Battlestar" };
                for (int i = 0; i < defs.Length; i++)
                {
                    if (defs[i] != null && GUI.Button(new Rect(10f + i * 130f, y, 124f, 24f), names[i]))
                        SpawnAssaultFriendly(defs[i]);
                }
                y += 30f;
                var airDefs = new[] { scene.witnessDef, scene.retributionDef, scene.sharkDef };
                var airNames = new[] { "Spawn Witness", "Spawn Retribution", "Spawn Shark" };
                var airAltitudes = new[] { 250f, 1500f, 50f };
                for (int i = 0; i < airDefs.Length; i++)
                {
                    if (airDefs[i] != null && GUI.Button(new Rect(10f + i * 130f, y, 124f, 24f), airNames[i]))
                        SpawnAssaultFriendly(airDefs[i], airAltitudes[i]);
                }
                y += 30f;
            }
            var first = logCount > LogSize ? logCount - LogSize : 0;
            for (var i = first; i < logCount; i++)
            {
                GUI.Label(new Rect(10f, y, 1200f, 20f), log[i % LogSize]);
                y += 20f;
            }
        }
    }
}
