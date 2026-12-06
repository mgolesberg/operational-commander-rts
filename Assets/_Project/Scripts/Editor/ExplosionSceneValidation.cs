using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OCP.Editor
{
    // Batchmode entry point. Run without -quit so Play Mode can complete.
    [InitializeOnLoad]
    public static class ExplosionSceneValidation
    {
        const string StateKey = "OCP.ExplosionSceneValidation";
        const string ReturnSceneKey = StateKey + ".ReturnScene";
        const string Scenes = "Assets/_Project/Scenes/";
        static readonly Dictionary<string, float> coverDamage = new Dictionary<string, float>();
        static int detonations;
        static int correctedVolleyLaunches;
        static bool correctedFollowUp;
        static double started;
        static bool transition;
        static bool wasRunningInBackground;

        static ExplosionSceneValidation()
        {
            if (SessionState.GetInt(StateKey, 0) == 0)
                return;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Application.logMessageReceived += OnLog;
        }

        [MenuItem("OCP/Validate Explosion Scenes")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetInt(StateKey, 0) != 0)
                return;
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            ValidateIndirectMath();
            SessionState.SetString(ReturnSceneKey, EditorSceneManager.GetActiveScene().path);
            TestSceneBuilder.BuildExplosivesScene();
            TestSceneBuilder.BuildExplosionCoverScene();
            SessionState.SetInt(StateKey, 1);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Application.logMessageReceived += OnLog;
            OpenAndPlay("Test_Explosives", 8, 19);
        }

        static void ValidateIndirectMath()
        {
            var origin = Vector3.zero;
            var aim = new Vector3(0f, 0f, 100f);
            var rng = new XorShift(1234);
            var inside = 0;
            var alongVariance = 0f;
            var acrossVariance = 0f;
            const int sampleCount = 10000;
            for (var i = 0; i < sampleCount; i++)
            {
                var error = IndirectTrajectory.Scatter(origin, aim, 10f, 2f, ref rng) - aim;
                alongVariance += error.z * error.z;
                acrossVariance += error.x * error.x;
                if (error.z * error.z / 200f + error.x * error.x / 50f <= 1f)
                    inside++;
            }

            var correction = new IndirectFireCorrection();
            correction.Observe(1, 3, true);
            correction.Observe(1, 3, false);
            var duration = IndirectTrajectory.Duration(100f, 200f, false);
            if (inside < 4700 || inside > 5300 || alongVariance < 3.7f * acrossVariance
                || alongVariance > 4.3f * acrossVariance
                || IndirectTrajectory.Cep(0f, 200f, 1f, 9f, 2f, 0f) != 1f
                || IndirectTrajectory.Cep(100f, 200f, 1f, 9f, 2f, 0f) != 3f
                || IndirectTrajectory.Cep(200f, 200f, 1f, 9f, 2f, 0f) != 9f
                || correction.Bonus(1, 3, true, 0.1f, 0.6f) != 0.1f
                || correction.Bonus(2, 3, true, 0.1f, 0.6f) != 0f
                || correction.Bonus(1, 3, false, 0.1f, 0.6f) != 0f
                || IndirectTrajectory.Duration(100f, 200f, true) <= duration
                || IndirectTrajectory.Lead(origin, aim, Vector3.forward, 200f, false).z <= aim.z)
                throw new InvalidOperationException("Indirect fire math validation failed.");

            for (var i = 0; i < 10; i++)
                correction.Observe(1, 3, true);
            if (correction.Bonus(1, 3, true, 0.1f, 0.6f) != 0.6f)
                throw new InvalidOperationException("Indirect fire correction exceeded its cap.");
        }

        static void OpenAndPlay(string name, int shots, int targets)
        {
            EditorSceneManager.OpenScene(Scenes + name + ".unity");
            var driver = UnityEngine.Object.FindAnyObjectByType<ExplosivesDemoDriver>();
            var chunks = UnityEngine.Object.FindObjectsByType<MeshFilter>();
            var terrainMeshes = 0;
            foreach (var filter in chunks)
                if (filter.name.StartsWith("Chunk_", StringComparison.Ordinal) && filter.sharedMesh != null)
                    terrainMeshes++;
            if (driver == null || driver.shots.Count != shots || driver.targets.Count != targets
                || terrainMeshes != 16 || Camera.main == null)
            {
                Fail(name + " has missing scene data");
                return;
            }
            foreach (var shot in driver.shots)
                if (shot.weapon == null)
                {
                    Fail(name + " has a missing weapon");
                    return;
                }
            foreach (var target in driver.targets)
                if (target.unit == null || target.unit.def == null)
                {
                    Fail(name + " has a missing target");
                    return;
                }
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                detonations = 0;
                correctedVolleyLaunches = 0;
                correctedFollowUp = false;
                coverDamage.Clear();
                transition = false;
                wasRunningInBackground = Application.runInBackground;
                Application.runInBackground = true;
                Time.captureFramerate = 50;
                QualitySettings.vSyncCount = 0;
                started = EditorApplication.timeSinceStartup;
                EditorApplication.update += CheckProgress;
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
                Application.runInBackground = wasRunningInBackground;
            else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetInt(StateKey, 0) == 2)
                OpenAndPlay("Test_ExplosionCover", 6, 6);
            else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetInt(StateKey, 0) == 3)
                RestoreScene();
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (transition || !EditorApplication.isPlaying)
                return;
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            {
                Fail("Play Mode reported " + message);
                return;
            }
            if (Regex.IsMatch(message, @"^Lane .+ hit \d+, killed \d+"))
                detonations++;
            if (message.StartsWith("Lane D volley: CEP ", StringComparison.Ordinal)
                && message.EndsWith("correction 10%", StringComparison.Ordinal))
                correctedVolleyLaunches++;
            if (message.StartsWith("Lane D follow-up: CEP ", StringComparison.Ordinal)
                && message.EndsWith("correction 20%", StringComparison.Ordinal))
                correctedFollowUp = true;
            var result = Regex.Match(message, @"^(.+?)\s+([\d.,]+) damage\s+\|");
            if (result.Success)
                coverDamage[result.Groups[1].Value] = float.Parse(result.Groups[2].Value, CultureInfo.CurrentCulture);
        }

        static void CheckProgress()
        {
            if (EditorApplication.timeSinceStartup - started > 110)
            {
                Fail("Timed out with " + detonations + " detonations and " + coverDamage.Count + " comparisons");
                return;
            }
            var phase = SessionState.GetInt(StateKey, 0);
            if (phase == 1 && detonations == 8)
            {
                if (correctedVolleyLaunches != 2 || !correctedFollowUp)
                {
                    Fail("Indirect fire correction did not advance once per firing event");
                    return;
                }
                Debug.Log("OCP VALIDATED: Test_Explosives completed all eight detonations and volley correction");
                transition = true;
                EditorApplication.update -= CheckProgress;
                SessionState.SetInt(StateKey, 2);
                EditorApplication.isPlaying = false;
            }
            else if (phase == 2 && coverDamage.Count == 6)
            {
                if (!(coverDamage["Infantry at trench bottom"] < coverDamage["Infantry head just below lip"]
                    && coverDamage["Infantry head just below lip"] < coverDamage["Infantry above trench"]
                    && coverDamage["Tank behind 2 m revetment"] < coverDamage["Tank behind 1 m revetment"]
                    && coverDamage["Tank behind 1 m revetment"] < coverDamage["Tank in the open"]))
                {
                    Fail("Cover damage did not decrease with trench depth and revetment size");
                    return;
                }
                transition = true;
                Debug.Log("OCP VALIDATED: Test_ExplosionCover completed all six comparisons in expected damage order");
                Finish(0);
            }
        }

        static void Fail(string reason)
        {
            transition = true;
            Debug.LogError("OCP VALIDATION FAILED: " + reason);
            Finish(1);
        }

        static void Finish(int code)
        {
            EditorApplication.update -= CheckProgress;
            if (Application.isBatchMode)
            {
                SessionState.EraseInt(StateKey);
                EditorApplication.Exit(code);
            }
            else if (EditorApplication.isPlaying)
            {
                SessionState.SetInt(StateKey, 3);
                EditorApplication.isPlaying = false;
            }
            else
                RestoreScene();
        }

        static void RestoreScene()
        {
            SessionState.EraseInt(StateKey);
            var path = SessionState.GetString(ReturnSceneKey, "");
            SessionState.EraseString(ReturnSceneKey);
            if (!string.IsNullOrEmpty(path))
                EditorSceneManager.OpenScene(path);
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Application.logMessageReceived -= OnLog;
        }
    }
}
