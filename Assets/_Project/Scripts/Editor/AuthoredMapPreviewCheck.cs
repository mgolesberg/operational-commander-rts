using System;
using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    [InitializeOnLoad]
    public static class AuthoredMapPreviewCheck
    {
        const string Key = "OCP.AuthoredMapPreviewCheck";

        static AuthoredMapPreviewCheck()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key, false))
                    EditorApplication.delayCall += Verify;
            };
        }

        // Batch entry point. Exit after inspecting the generated scene in Play Mode.
        public static void Run() => StartPreview("Meadow");
        public static void RunCrucible() => StartPreview("Resources/OcpMaps/Crucible");
        public static void RunGettysburg() => StartPreview("Resources/OcpMaps/Gettysburg");

        static void StartPreview(string map)
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run this check in batch mode.");
            var source = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Data/Maps/" + map + ".txt");
            TestSceneBuilder.CreateAuthoredMapPreview(source);
            SessionState.SetBool(Key, true);
            EditorApplication.isPlaying = true;
        }

        static void Verify()
        {
            SessionState.EraseBool(Key);
            try
            {
                var preview = Camera.main.GetComponent<AuthoredMapPreview>();
                var map = AuthoredMap.Parse(preview.mapFile.text);
                var ground = GameObject.Find(preview.mapFile.name);
                var meshes = ground.GetComponentsInChildren<MeshFilter>();
                int width = map.Columns * AuthoredMap.CellMeters, height = map.Rows * AuthoredMap.CellMeters;
                int chunk = map.Preset == "Crucible" ? 1000 : map.Preset == "Gettysburg" ? 2000 : 50;
                if (Camera.main.GetComponent<RtsCamera>().maxX != width ||
                    meshes.Length != ((width + chunk - 1) / chunk) * ((height + chunk - 1) / chunk))
                    throw new InvalidOperationException("Preview bounds or chunk count differ from the authored map.");
                foreach (var mesh in meshes)
                    if (mesh.sharedMesh == null || mesh.sharedMesh.vertexCount == 0 ||
                        mesh.GetComponent<MeshRenderer>().sharedMaterials.Length != MapView.SubmeshCount)
                        throw new InvalidOperationException("Missing terrain mesh or materials.");
                Debug.Log("Authored map Play Mode preview passed.");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
