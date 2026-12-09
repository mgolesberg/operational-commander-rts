using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OCP.Editor
{
    [InitializeOnLoad]
    public static class TerrainLaneSceneValidation
    {
        private const string Key = "OCP.TerrainLaneSceneValidation";
        private const string SceneRoot = "Assets/_Project/Scenes/";
        private static double deadline;
        private static string lastScene;

        static TerrainLaneSceneValidation()
        {
            if (SessionState.GetInt(Key, 0) != 0)
                EditorApplication.playModeStateChanged += OnPlayMode;
        }

        [MenuItem("OCP/Validate Terrain Speed Scenes")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            lastScene = EditorSceneManager.GetActiveScene().path;
            SessionState.SetString(Key + ".Scene", lastScene);
            TestSceneBuilder.BuildAllTestScenes();
            VerifyAssetsAndSavedViews();
            EditorSceneManager.OpenScene(SceneRoot + "Test_Map.unity");
            SessionState.SetInt(Key, 1);
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.isPlaying = true;
        }

        private static void VerifyAssetsAndSavedViews()
        {
            UnitDef buggy = UnitAsset("PulsarBuggy");
            UnitDef mortar = UnitAsset("SelfPropelledMediumMortar");
            UnitDef tank = UnitAsset("IronCurtainTank");
            CheckDimensions(buggy, 3f, 2.5f, 6f, 6f);
            CheckDimensions(mortar, 2.7f, 2.2f, 4.9f, 4.9f);
            CheckDimensions(tank, 3.6f, 2.26f, 6.86f, 9.53f);
            UnitDef infantry = UnitAsset("Infantry");
            CheckDimensions(infantry, 1f, 2f, 1f, 1f);
            Near(infantry.topSpeedForwardMS, 2.5f, 0.0001f);
            Near(infantry.cruiseSpeedMS, 2.5f, 0.0001f);
            Near(infantry.topSpeedReverseMS, 1f, 0.0001f);
            Near(infantry.directMounts[0].movingAccuracyReduction, 0.4f, 0.0001f);
            Near(buggy.topSpeedForwardMS, 34.7f, 0.0001f);
            Near(buggy.cruiseSpeedMS, 34.7f, 0.0001f);
            Near(mortar.topSpeedForwardMS, 17.78f, 0.0001f);
            Near(mortar.cruiseSpeedMS, 17.78f, 0.0001f);
            if (mortar.projectileAmmoCapacity[0] != 114) throw new InvalidOperationException("Mortar capacity must be 114.");
            var cannon = tank.directMounts[0];
            Near(cannon.minElevationDeg, -5f, 0.0001f);
            Near(cannon.maxElevationDeg, 13f, 0.0001f);
            Near(cannon.verticalDegS, 5f, 0.0001f);
            var savedModels = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { SceneRoot.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!System.IO.Path.GetFileName(path).StartsWith("Test_", StringComparison.Ordinal)) continue;
                EditorSceneManager.OpenScene(path);
                foreach (Unit unit in UnityEngine.Object.FindObjectsByType<Unit>())
                {
                    var filters = unit.GetComponentsInChildren<MeshFilter>();
                    if (unit.def == null || unit.GetComponent<YawBillboard>() != null || filters.Length == 0 ||
                        filters.Any(x => x.sharedMesh == null) ||
                        unit.GetComponentsInChildren<MeshRenderer>().Any(x => x.sharedMaterials.Any(m => m == null)))
                        throw new InvalidOperationException($"Missing 3D unit render in {path}: {unit.name}.");
                    savedModels++;
                }
            }
            if (savedModels == 0) throw new InvalidOperationException("Saved scene models were not found.");
            Debug.Log($"OCP: verified assets and {savedModels} saved 3D unit views.");
        }

        private static UnitDef UnitAsset(string name) =>
            AssetDatabase.LoadAssetAtPath<UnitDef>($"Assets/_Project/Data/Units/{name}.asset");

        private static void CheckDimensions(UnitDef def, float width, float height, float length, float totalLength)
        {
            var root = UnitFactory.Spawn(def, Vector3.zero, def.name);
            try
            {
                Vector3 size = root.GetComponent<BoxCollider>().size;
                Near(size.x, width, 0.001f);
                Near(size.y, height, 0.001f);
                Near(size.z, length, 0.001f);
                var filters = root.GetComponentsInChildren<MeshFilter>();
                bool first = true;
                Bounds bounds = default;
                foreach (MeshFilter filter in filters)
                {
                    if (filter.sharedMesh == null) throw new InvalidOperationException("Missing mesh on " + filter.name);
                    foreach (Vector3 vertex in filter.sharedMesh.vertices)
                    {
                        Vector3 point = filter.transform.TransformPoint(vertex);
                        if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                        else bounds.Encapsulate(point);
                    }
                }
                Near(bounds.size.x, width, 0.001f);
                Near(bounds.size.y, height, 0.001f);
                Near(bounds.size.z, totalLength, 0.001f);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                deadline = EditorApplication.timeSinceStartup + 30;
                EditorApplication.update += Validate;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                lastScene = SessionState.GetString(Key + ".Scene", "");
                bool success = SessionState.GetInt(Key, 0) == 3;
                SessionState.EraseInt(Key);
                SessionState.EraseString(Key + ".Scene");
                EditorApplication.playModeStateChanged -= OnPlayMode;
                if (Application.isBatchMode) EditorApplication.Exit(success ? 0 : 1);
                else if (!string.IsNullOrEmpty(lastScene)) EditorSceneManager.OpenScene(lastScene);
            }
        }

        private static void Validate()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Scene course did not initialize.");
                if (SessionState.GetInt(Key, 0) == 1)
                {
                    var map = UnityEngine.Object.FindAnyObjectByType<MapTestDriver>();
                    if (map == null || !map.SpeedCourseReady) return;
                    map.CompleteSpeedValidation();
                    Near(map.LaneArrivalSeconds(0), 111f / 30f, 0.15f);
                    Near(map.LaneArrivalSeconds(1), 137f / 30f, 0.15f);
                    Debug.Log($"OCP: Sim Map lanes road {map.LaneArrivalSeconds(0):F2}s, rough {map.LaneArrivalSeconds(1):F2}s.");
                    SessionState.SetInt(Key, 2);
                    EditorSceneManager.LoadSceneInPlayMode(SceneRoot + "Test_TerrainSpeed.unity",
                        new LoadSceneParameters(LoadSceneMode.Single));
                    return;
                }

                var terrain = UnityEngine.Object.FindAnyObjectByType<TerrainSpeedTestDriver>();
                if (terrain == null || !terrain.SpeedCourseReady) return;
                if (terrain.LaneUnitCount != 32) throw new InvalidOperationException("Expected 32 Sim terrain lanes.");
                terrain.CompleteSpeedValidation();
                float[] results = Enumerable.Range(0, 32).Select(terrain.LaneArrivalSeconds).ToArray();
                if (results.Any(t => t <= 0f)) throw new InvalidOperationException("A Sim terrain lane did not finish.");
                Near(results[5], 30.9f, 0.001f);
                Near(results[9], 47f, 0.001f);
                Near(results[29], 117f, 0.001f);
                terrain.RestartSpeedValidation();
                terrain.CompleteSpeedValidation();
                for (int i = 0; i < results.Length; i++) Near(terrain.LaneArrivalSeconds(i), results[i], 0f);
                Debug.Log($"OCP: all 32 Sim terrain lanes and restart passed. Buggy road {results[5]:F2}s, rough {results[9]:F2}s, water {results[29]:F2}s.");
                Finish(true);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Finish(false);
            }
        }

        private static void Near(float actual, float expected, float tolerance)
        {
            if (Mathf.Abs(actual - expected) > tolerance)
                throw new InvalidOperationException($"Expected {expected} ± {tolerance}, got {actual}.");
        }

        private static void Finish(bool passed)
        {
            EditorApplication.update -= Validate;
            SessionState.SetInt(Key, passed ? 3 : 4);
            EditorApplication.isPlaying = false;
        }
    }
}
