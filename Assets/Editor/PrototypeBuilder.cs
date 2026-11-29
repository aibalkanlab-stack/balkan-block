using System;
using System.IO;
using BalkanBlock.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BalkanBlock.EditorTools
{
    public static class PrototypeBuilder
    {
        private const string ScenePath = "Assets/Scenes/BalkanBlock.unity";
        private const string MaterialPath = "Assets/Resources/BalkanBlockDefaultLit.mat";
        private static string BuildPath => Environment.GetEnvironmentVariable("BB_BUILD_PATH") ?? "Builds/BalkanBlock-Windows/BalkanBlock.exe";
        private const string WebGLBuildPath = "Builds/BalkanBlock-WebGL";
        private const string ArtifactPath = "Artifacts";

        [MenuItem("Balkan Block/Pripremi prototip i scenu")]
        public static void PrepareProject()
        {
            EnsureFolder("Assets/Scenes");
            EnsureFolder("Assets/Resources");
            Directory.CreateDirectory(ArtifactPath);
            ConfigureProjectSettings();
            CreateDefaultMaterial();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject bootstrap = new GameObject("Balkan Block");
            bootstrap.AddComponent<GameBootstrap>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"Balkan Block prototip pripremljen: {ScenePath}");
        }

        [MenuItem("Balkan Block/Build Windows")]
        public static void BuildWindows()
        {
            PrepareProject();
            Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException($"Build nije uspeo: {summary.result}");
            }

            Debug.Log($"Windows build uspeo: {BuildPath} ({summary.totalSize} bajtova)");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        [MenuItem("Balkan Block/Build WebGL")]
        public static void BuildWebGL()
        {
            PrepareProject();
            Directory.CreateDirectory(Path.GetDirectoryName(WebGLBuildPath));
            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WebGLBuildPath,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException($"WebGL build nije uspeo: {summary.result}");
            }

            Debug.Log($"WebGL build uspeo: {WebGLBuildPath} ({summary.totalSize} bajtova)");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        [MenuItem("Balkan Block/Snimi meni")]
        public static void CaptureMenu()
        {
            if (EditorApplication.isPlaying)
            {
                CaptureAfterFrames("menu.png", 90);
                return;
            }

            EditorSceneManager.OpenScene(ScenePath);
            EditorApplication.isPlaying = true;
            EditorApplication.update += WaitForMenuCapture;
        }

        [MenuItem("Balkan Block/Snimi igru")]
        public static void CaptureGameplay()
        {
            if (EditorApplication.isPlaying)
            {
                GameBootstrap game = UnityEngine.Object.FindAnyObjectByType<GameBootstrap>();
                game?.StartMatch();
                CaptureAfterFrames("gameplay.png", 150);
                return;
            }

            EditorSceneManager.OpenScene(ScenePath);
            EditorApplication.isPlaying = true;
            EditorApplication.update += WaitForGameplayCapture;
        }

        private static void WaitForMenuCapture()
        {
            EditorApplication.update -= WaitForMenuCapture;
            CaptureAfterFrames("menu.png", 90);
        }

        private static void WaitForGameplayCapture()
        {
            int warmupFrames = 5;
            EditorApplication.CallbackFunction warmup = null;
            warmup = () =>
            {
                if (--warmupFrames > 0)
                {
                    return;
                }

                EditorApplication.update -= warmup;
                GameBootstrap game = UnityEngine.Object.FindAnyObjectByType<GameBootstrap>();
                if (game?.Player != null)
                {
                    game.StartMatch();
                }

                CaptureAfterFrames("gameplay.png", 150);
            };
            EditorApplication.update += warmup;
        }

        private static void CaptureAfterFrames(string fileName, int frameCount)
        {
            Directory.CreateDirectory(ArtifactPath);
            int remaining = frameCount;
            int capturedFrames = 0;
            EditorApplication.CallbackFunction callback = null;
            callback = () =>
            {
                if (remaining > 0)
                {
                    remaining--;
                    return;
                }

                if (capturedFrames == 0)
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(ArtifactPath, fileName), 4);
                    Debug.Log($"Screenshot zatrazen: {Path.GetFullPath(Path.Combine(ArtifactPath, fileName))}");
                }

                capturedFrames++;
                if (capturedFrames <= 20)
                {
                    return;
                }

                EditorApplication.update -= callback;
                EditorApplication.isPlaying = false;
            };
            EditorApplication.update += callback;
        }

        private static void ConfigureProjectSettings()
        {
            Time.fixedDeltaTime = 1f / 60f;
            Time.maximumDeltaTime = 0.1f;
            QualitySettings.vSyncCount = 0;

            SerializedObject playerSettings = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
            SerializedProperty inputHandler = playerSettings.FindProperty("activeInputHandler");
            if (inputHandler != null)
            {
                inputHandler.intValue = 2;
            }

            SerializedProperty splash = playerSettings.FindProperty("m_ShowUnitySplashScreen");
            if (splash != null)
            {
                splash.boolValue = false;
            }

            playerSettings.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject timeManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset")[0]);
            SerializedProperty fixedTimestep = timeManager.FindProperty("Fixed Timestep");
            if (fixedTimestep != null)
            {
                fixedTimestep.floatValue = 1f / 60f;
                timeManager.ApplyModifiedProperties();
            }

            PlayerSettings.productName = "Balkan Block";
            PlayerSettings.companyName = "Balkan Block Studio";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.fullScreenMode = FullScreenMode.ExclusiveFullScreen;
            PlayerSettings.runInBackground = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            AssetDatabase.SaveAssets();
        }

        private static void CreateDefaultMaterial()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            Shader standard = Shader.Find("Standard");
            if (standard != null)
            {
                material.shader = standard;
            }

            material.color = Color.white;
            material.SetFloat("_Glossiness", 0.12f);
            material.SetFloat("_Metallic", 0.02f);
            EditorUtility.SetDirty(material);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int separator = path.LastIndexOf('/');
            string parent = separator <= 0 ? "Assets" : path.Substring(0, separator);
            string folder = path.Substring(separator + 1);
            AssetDatabase.CreateFolder(parent, folder);
        }
    }
}
