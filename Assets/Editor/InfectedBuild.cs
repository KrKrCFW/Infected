using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Infected.EditorTools
{
    /// <summary>
    /// One-click Windows build of the playable prototype.
    /// Menu: Infected/Build Windows Player. Headless: -executeMethod Infected.EditorTools.InfectedBuild.BuildWindowsPlayer
    /// </summary>
    public static class InfectedBuild
    {
        public const string BuildDirectory = "Builds/Windows";
        public const string ExecutableName = "Infected.exe";

        [MenuItem("Infected/Build Windows Player", true)]
        private static bool CanBuildWindowsPlayer() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Build Windows Player")]
        public static void BuildWindowsPlayer()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                const string message = "[InfectedBuild] Refusing to build while Play mode is active.";
                Debug.LogWarning(message);
                if (Application.isBatchMode) throw new BuildFailedException(message);
                return;
            }

            if (!File.Exists(InfectedSceneBuilder.LobbyScenePath))
            {
                if (!InfectedSceneBuilder.BuildLobbyScene())
                {
                    const string message = "[InfectedBuild] Waiting lobby scene could not be generated.";
                    Debug.LogError(message);
                    if (Application.isBatchMode) throw new BuildFailedException(message);
                    return;
                }
            }

            if (!File.Exists(InfectedSceneBuilder.ScenePath))
            {
                if (!InfectedSceneBuilder.BuildScene())
                {
                    const string message = "[InfectedBuild] Demo scene could not be generated.";
                    Debug.LogError(message);
                    if (Application.isBatchMode) throw new BuildFailedException(message);
                    return;
                }
            }
            else if (!Application.isBatchMode)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    Debug.Log("[InfectedBuild] Build cancelled.");
                    return;
                }
                EditorSceneManager.OpenScene(InfectedSceneBuilder.ScenePath, OpenSceneMode.Single);
            }

            // BuildPlayerOptions supplies the scenes explicitly; never wipe the project's existing build list.
            // Index 0 = waiting lobby (startup scene), index 1 = school main map.
            Directory.CreateDirectory(BuildDirectory);

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { InfectedSceneBuilder.LobbyScenePath, InfectedSceneBuilder.ScenePath },
                locationPathName = Path.Combine(BuildDirectory, ExecutableName),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result != BuildResult.Succeeded)
            {
                string message = $"[InfectedBuild] Windows build failed: {summary.result}, {summary.totalErrors} error(s).";
                Debug.LogError(message);
                if (Application.isBatchMode) throw new BuildFailedException(message);
                return;
            }

            Debug.Log($"[InfectedBuild] Windows build succeeded: {summary.outputPath} ({summary.totalSize / (1024f * 1024f):0.0f} MB, " +
                      $"{summary.totalTime.TotalSeconds:0.0}s).");
            // Batch success returns normally: -quit ends the session and Unity writes the graceful shutdown marker.
            // Failures throw BuildFailedException so batchmode aborts with a non-zero exit code.
        }
    }
}
