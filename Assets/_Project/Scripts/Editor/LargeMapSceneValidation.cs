using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OCP.Editor
{
    // Headless load + move-order check for the two large-map probe scenes.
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

        static OrdersDriver driver;
        static readonly Dictionary<int, Vector3> startPositions = new Dictionary<int, Vector3>();
        static readonly List<int> orderedIds = new List<int>();
        static double enteredAt;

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

        [MenuItem("OCP/Validate Gettysburg Scene")]
        public static void ValidateGettysburgScene()
        {
            ValidateScene("Assets/_Project/Scenes/Test_Gettysburg.unity");
        }

        public static void ValidateScene(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            driver = Object.FindFirstObjectByType<OrdersDriver>();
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
            driver = Object.FindFirstObjectByType<OrdersDriver>();
            driver.simSpeed = 10f;
            enteredAt = EditorApplication.timeSinceStartup;
            var units = Object.FindObjectsOfType<Unit>();
            Debug.Log("LARGE-MAP-VALIDATION: units found=" + units.Length);
            foreach (var unit in units)
            {
                if (unit == null || unit.unitId < 0 || !driver.Sim.IsAlive(unit.unitId))
                    continue;
                startPositions[unit.unitId] = unit.transform.position;
                var tx = Mathf.Min(unit.transform.position.x + MoveDistance, driver.mapSize - 10f);
                driver.Sim.SetPriorityMove(unit.unitId, tx, unit.transform.position.z);
                orderedIds.Add(unit.unitId);
            }
            Debug.Log("LARGE-MAP-VALIDATION: ordered=" + orderedIds.Count);
        }

        static void TickMoveTest()
        {
            if (!SessionState.GetBool(ArmedKey, false) || driver == null)
                return;
            var done = true;
            var failures = 0;
            foreach (var id in orderedIds)
            {
                var unit = FindUnit(id);
                var end = unit == null ? startPositions[id] : unit.transform.position;
                var d = Vector2.Distance(
                    new Vector2(startPositions[id].x, startPositions[id].z),
                    new Vector2(end.x, end.z));
                if (unit == null || d < PassDistance)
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
                    var pass = unit != null && d >= PassDistance;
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

        static Unit FindUnit(int id)
        {
            foreach (var unit in Object.FindObjectsOfType<Unit>())
            {
                if (unit != null && unit.unitId == id)
                    return unit;
            }
            return null;
        }
    }
}
