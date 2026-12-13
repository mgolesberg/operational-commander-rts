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
        readonly List<(int Id, int Side, DirectFireDomain Domain)> livingUnits =
            new List<(int, int, DirectFireDomain)>();
        readonly string[] log = new string[LogSize];
        int logCount;
        int redBuggy = -1;
        bool pingFlip;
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

        internal DemoScenarioScript(ScenarioBootstrap scene)
        {
            this.scene = scene;
            PushLog("Orders demo start -- seed " + scene.seed);
        }

        internal void Tick(float time)
        {
            clock = time;
            CountDeaths();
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
                PushLog("Unit " + unit.Id + " destroyed");
            }
        }

        internal void SpawnForces()
        {
            // Large-map probe scenes are friendly-only: a small combined-arms
            // group the player can move around, no enemies, nothing scripted.
            if (scene.scenario == ScenarioBootstrap.DemoScenario.Crucible || scene.scenario == ScenarioBootstrap.DemoScenario.Gettysburg)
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
            var hider = scene.SpawnUnit(scene.infantryDef, 0, 120f, 160f);
            scene.Match.IssueOrder(hider, UnitOrder.Hide);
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

        // Trench Rat test: 5 infantry start on the trench floor with an
        // enemy tank 300m north. The trench is open on the south
        // (friendly) side via a -1m ramp step; the north lip stays a
        // full wall. They wait 5s in the trench on Hide (feet on -3,
        // head below -1) so the hold is visible, then swap to Idle and
        // rise to the sit (rim-1, head out) to fire from the trench.
        // Nobody leaves: the cell markers stay over the trench.
        void SpawnTrenchRat()
        {
            var enemy = scene.playerSide == 0 ? 1 : 0;
            trenchTank = scene.SpawnUnit(scene.tankDef, enemy, 350f, 600f);
            scene.Match.IssueOrder(trenchTank, UnitOrder.Idle);
            var placed = 0;
            for (var x = 340; x <= 360 && placed < 5; x += 5)
            {
                var floor = FindTrenchFloor(x);
                if (floor < 0)
                    continue;
                var id = scene.SpawnUnit(scene.infantryDef, scene.playerSide, x + 0.5f, floor + 0.5f);
                trenchIds.Add(id);
                scene.Match.IssueOrder(id, UnitOrder.Hide);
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
            PushLog("Trench team rising to the sit, weapons free");
        }

        // Order Queue verification (F-001 + F-002): a blue idle squad
        // west, one silent enemy tank east. Nothing is ordered for the
        // player and nothing shoots back: select blue, queue legs with
        // Shift+M/A/G or shift+right-click, S clears the queue, and
        // walk the attack modes (attack-move, chase, attack-ground)
        // onto the Hide tank. Camera: F1-F4 recall views, Ctrl+F1-F4
        // stores, I/J/K/L rotates right-handed, ' jumps to selection.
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
            scene.Match.IssueOrder(t1, UnitOrder.Hide);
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

        internal void Draw()
        {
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
                title = "Buggy vs infantry";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
                title = "Trench rat";
            else if (scene.scenario == ScenarioBootstrap.DemoScenario.Crucible)
                title = "The Crucible (10km bowl, friendlies only)";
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
            var first = logCount > LogSize ? logCount - LogSize : 0;
            for (var i = first; i < logCount; i++)
            {
                GUI.Label(new Rect(10f, y, 1200f, 20f), log[i % LogSize]);
                y += 20f;
            }
        }
    }
}
