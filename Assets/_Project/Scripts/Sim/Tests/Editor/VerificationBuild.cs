using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sim.Tests
{
    public static class VerificationBuild
    {
        public static void BuildWindows()
        {
            const string scenePath = "Assets/_Project/Scenes/Test_SimVerification.unity";
            const string executable = "Build/SimVerification/SimVerification.exe";
            if (File.Exists(scenePath)) throw new InvalidOperationException("Verification scene path is in use.");
            Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            new GameObject("Simulation Verification").AddComponent<VerificationPlayer>();
            try
            {
                if (!EditorSceneManager.SaveScene(scene, scenePath))
                    throw new InvalidOperationException("Unable to save the generated verification scene.");
                BuildReport report = BuildPipeline.BuildPlayer(new[] { scenePath }, executable,
                    BuildTarget.StandaloneWindows64, BuildOptions.Development | BuildOptions.StrictMode);
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException($"Sim verification build failed: {report.summary.result}.");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                AssetDatabase.DeleteAsset(scenePath);
            }
        }
    }
}
