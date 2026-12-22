using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OCP.Editor
{
    // Headless load and move-order check for probe scenes.
    // One scene per batch run: each entry opens its scene, enters Play Mode,
    // orders every living unit 150m east at 10x sim speed, requires >= 30m
    // displacement, then exits Play Mode and quits with the failure count.
    // Domain reloads wipe statics, so the armed flag and failure count cross
    // the reload in SessionState and the play-mode hook is re-armed by
    // InitializeOnLoadMethod after every load. Existing gates already cover
    // the order path; this proves the scenes load and friendlies displace
    // with zero load errors.
    public static class LargeMapSceneValidation
    {
        const float MoveDistance = 150f;
        const float PassDistance = 30f;
        const double TimeoutSeconds = 120.0;
        const string ArmedKey = "LargeMapSceneValidation.Armed";
        const string FailuresKey = "LargeMapSceneValidation.Failures";

        static ScenarioBootstrap driver;
        static readonly Dictionary<int, Vector3> startPositions = new Dictionary<int, Vector3>();
        static readonly List<int> orderedIds = new List<int>();
        static double enteredAt;
        static int mortarTarget;
        static long mortarTargetHealth;
        static int trenchTank;
        static int setupFailures;

        [InitializeOnLoadMethod]
        static void ReArm()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        [MenuItem("OCP/Validate Crucible Scene")]
        public static void ValidateCrucibleScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_Crucible.unity");
        }

        [MenuItem("OCP/Validate Crucible Assault Scene")]
        public static void ValidateCrucibleAssaultScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_CrucibleAssault.unity");
        }

        [MenuItem("OCP/Validate Gettysburg Scene")]
        public static void ValidateGettysburgScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_Gettysburg.unity");
        }

        public static void ValidateOrderQueueScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_OrderQueue.unity");
        }

        public static void ValidateMortarRangeScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_MortarRange.unity");
        }

        public static void ValidateTrenchRatScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_TrenchRat.unity");
        }

        public static void ValidateScene(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            driver = Object.FindAnyObjectByType<ScenarioBootstrap>();
            if (!scene.IsValid() || driver == null)
            {
                Debug.LogError("LARGE-MAP-VALIDATION: FAIL load " + path);
                Debug.Log("LARGE-MAP-VALIDATION-DONE failures=1");
                EditorApplication.Exit(1);
                return;
            }
            Debug.Log("LARGE-MAP-VALIDATION: loaded " + path
                + " scenario=" + driver.scenario + " mapSize=" + driver.mapSize);
            SessionState.SetBool(ArmedKey, true);
            SessionState.SetInt(FailuresKey, 0);
            EditorApplication.EnterPlaymode();
        }

        static void OnPlayMode(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(ArmedKey, false))
                return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                BeginMoveTest();
                EditorApplication.update -= TickMoveTest;
                EditorApplication.update += TickMoveTest;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(ArmedKey, false);
                EditorApplication.update -= TickMoveTest;
                var failures = SessionState.GetInt(FailuresKey, 1);
                Debug.Log("LARGE-MAP-VALIDATION-DONE failures=" + failures);
                EditorApplication.Exit(failures);
            }
        }

        static void BeginMoveTest()
        {
            startPositions.Clear();
            orderedIds.Clear();
            setupFailures = 0;
            driver = Object.FindAnyObjectByType<ScenarioBootstrap>();
            driver.simSpeed = 10f;
            enteredAt = EditorApplication.timeSinceStartup;
            var units = Object.FindObjectsByType<Unit>();
            Debug.Log("LARGE-MAP-VALIDATION: units found=" + units.Length);
            if (driver.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault)
                ValidateAssaultEngagement(units);
            if (driver.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
            {
                trenchTank = -1;
                foreach (var unit in units)
                {
                    if (unit.side != driver.playerSide && unit.def == driver.tankDef)
                        trenchTank = unit.unitId;
                    else if (unit.side == driver.playerSide && driver.Match.Orders.BaseY(unit.unitId) <= -2f)
                    {
                        orderedIds.Add(unit.unitId);
                        startPositions[unit.unitId] = unit.transform.position;
                    }
                }
                return;
            }
            if (driver.scenario == ScenarioBootstrap.DemoScenario.MortarRange)
            {
                mortarTarget = -1;
                Unit shooter = null;
                foreach (var unit in units)
                {
                    if (unit.def == driver.mortarDef)
                        shooter = unit;
                    if (unit.side != driver.playerSide &&
                        Vector2.Distance(new Vector2(unit.transform.position.x, unit.transform.position.z),
                            new Vector2(95.5f, 157.5f)) < 1f)
                    {
                        mortarTarget = unit.unitId;
                        mortarTargetHealth = driver.Match.Orders.HP(mortarTarget);
                    }
                }
                if (shooter != null && mortarTarget >= 0)
                    driver.Match.IssueOrder(shooter.unitId, UnitOrder.AttackGround, 95.5f, 157.5f);
                return;
            }
            bool orderQueue = driver.scenario == ScenarioBootstrap.DemoScenario.OrderQueue;
            foreach (var unit in units)
            {
                if (unit == null || unit.unitId < 0 || !driver.Match.Orders.IsAlive(unit.unitId))
                    continue;
                if (orderQueue && unit.side != driver.playerSide)
                    continue;
                startPositions[unit.unitId] = unit.transform.position;
                var tx = Mathf.Min(unit.transform.position.x + MoveDistance, driver.mapSize - 10f);
                if (orderQueue)
                {
                    driver.Match.IssueOrder(unit.unitId, UnitOrder.Move, unit.transform.position.x + 15f, unit.transform.position.z);
                    driver.Match.IssueOrder(unit.unitId, UnitOrder.PriorityMove, tx, unit.transform.position.z, queue: true);
                }
                else
                {
                    driver.Match.IssueOrder(unit.unitId, UnitOrder.PriorityMove, tx, unit.transform.position.z);
                }
                orderedIds.Add(unit.unitId);
            }
            Debug.Log("LARGE-MAP-VALIDATION: ordered=" + orderedIds.Count);
        }

        static void ValidateAssaultEngagement(Unit[] units)
        {
            int guns = 0;
            foreach (var unit in units)
            {
                if (unit.side == driver.playerSide || (unit.def != driver.mortarDef && unit.def != driver.sovereignDef))
                    continue;
                guns++;
                bool passes = driver.Match.Orders.TryGetEngagement(unit.unitId, out var mode, out var distance,
                    out bool hasDistance) && mode == EngageMode.AnyTarget && hasDistance &&
                    distance == AutoEngageDistance.Full && driver.Battery?.At(unit.unitId, 0)?.Rounds > 0;
                if (!passes)
                {
                    Debug.LogError("LARGE-MAP-VALIDATION: expected a loaded artillery primary and Fire at Will at 100% on " + unit.unitId);
                    setupFailures++;
                }
            }
            if (guns != CrucibleAssaultPlan.Mortars + CrucibleAssaultPlan.Sovereigns)
            {
                Debug.LogError("LARGE-MAP-VALIDATION: expected ten hostile artillery units, found " + guns);
                setupFailures++;
            }
        }

        static void TickMoveTest()
        {
            if (!SessionState.GetBool(ArmedKey, false) || driver == null)
                return;
            if (driver.scenario == ScenarioBootstrap.DemoScenario.MortarRange)
            {
                TickMortarTest();
                return;
            }
            if (driver.scenario == ScenarioBootstrap.DemoScenario.TrenchRat)
            {
                TickTrenchTest();
                return;
            }
            var done = true;
            var failures = setupFailures;
            foreach (var id in orderedIds)
            {
                var unit = FindUnit(id);
                var end = unit == null ? startPositions[id] : unit.transform.position;
                var d = Vector2.Distance(
                    new Vector2(startPositions[id].x, startPositions[id].z),
                    new Vector2(end.x, end.z));
                if (!MovePassed(id, unit, d))
                    done = false;
            }
            var timedOut = EditorApplication.timeSinceStartup - enteredAt > TimeoutSeconds;
            if (done || timedOut)
            {
                foreach (var id in orderedIds)
                {
                    var unit = FindUnit(id);
                    var end = unit == null ? startPositions[id] : unit.transform.position;
                    var d = Vector2.Distance(
                        new Vector2(startPositions[id].x, startPositions[id].z),
                        new Vector2(end.x, end.z));
                    var pass = MovePassed(id, unit, d);
                    if (!pass)
                        failures++;
                    Debug.Log("LARGE-MAP-VALIDATION: unit " + id
                        + " displaced=" + d.ToString("F1") + "m " + (pass ? "PASS" : "FAIL"));
                }
                if (orderedIds.Count == 0)
                {
                    Debug.LogError("LARGE-MAP-VALIDATION: FAIL no units ordered");
                    failures++;
                }
                if (timedOut && !done)
                    Debug.LogError("LARGE-MAP-VALIDATION: FAIL timeout");
                SessionState.SetInt(FailuresKey, failures);
                EditorApplication.update -= TickMoveTest;
                EditorApplication.ExitPlaymode();
            }
        }

        static void TickMortarTest()
        {
            bool impact = driver.Battery != null && driver.Battery.ImpactCount > 0;
            bool timedOut = EditorApplication.timeSinceStartup - enteredAt > TimeoutSeconds;
            if (!impact && !timedOut) return;
            bool damaged = impact && driver.Battery.LaunchCount > 0 && mortarTarget >= 0 &&
                driver.Match.Orders.HP(mortarTarget) < mortarTargetHealth;
            Debug.Log("MORTAR-RANGE-VALIDATION: launch, impact and target damage " + (damaged ? "PASS" : "FAIL"));
            SessionState.SetInt(FailuresKey, damaged ? 0 : 1);
            EditorApplication.update -= TickMoveTest;
            EditorApplication.ExitPlaymode();
        }

        static void TickTrenchTest()
        {
            var orders = driver.Match.Orders;
            bool firingHeight = orderedIds.Count == 5;
            foreach (int id in orderedIds)
            {
                var unit = FindUnit(id);
                var start = startPositions[id];
                firingHeight &= unit != null && orders.GetOrder(id) == UnitOrder.Idle &&
                    Mathf.Abs(orders.BaseY(id) + unit.def.heightM - 0.36f) <= 0.01f &&
                    Mathf.Abs(unit.transform.position.x - start.x) <= 0.01f &&
                    Mathf.Abs(unit.transform.position.z - start.z) <= 0.01f;
            }
            bool clearedLip = false;
            foreach (var shot in driver.Match.Orders.FiredShots)
                clearedLip |= orderedIds.Contains(shot.shooterId) && shot.oy > 0f && shot.dist >= 290f;
            bool tankReady = trenchTank >= 0 && orders.TryGetTrackedUnit(trenchTank, out var tank) &&
                orders.GetOrder(trenchTank) == UnitOrder.Idle &&
                Mathf.Abs(Mathf.DeltaAngle(tank.yaw * Mathf.Rad2Deg, 180f)) <= 1f;
            bool passed = firingHeight && clearedLip && tankReady;
            if (!passed && EditorApplication.timeSinceStartup - enteredAt <= TimeoutSeconds) return;
            Debug.Log($"TRENCH-RAT-VALIDATION: firing height={firingHeight}, shot across lip={clearedLip}, tank facing trench on Idle={tankReady} " + (passed ? "PASS" : "FAIL"));
            SessionState.SetInt(FailuresKey, passed ? 0 : 1);
            EditorApplication.update -= TickMoveTest;
            EditorApplication.ExitPlaymode();
        }

        static bool MovePassed(int id, Unit unit, float distance)
        {
            return unit != null && driver.Match.Orders.TryGetTrackedUnit(id, out _) && distance >= PassDistance &&
                (driver.scenario != ScenarioBootstrap.DemoScenario.OrderQueue ||
                    (driver.Match.Orders.GetOrder(id) == UnitOrder.Idle &&
                     driver.Match.Orders.QueuedCount(id) == 0));
        }

        static Unit FindUnit(int id)
        {
            foreach (var unit in Object.FindObjectsByType<Unit>())
            {
                if (unit != null && unit.unitId == id)
                    return unit;
            }
            return null;
        }
    }
}
