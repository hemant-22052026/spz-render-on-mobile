#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SPZRuntimeViewer;
using Gsplat;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace SPZRuntimeViewer.Editor
{
    [InitializeOnLoad]
    static class SPZRuntimeViewerSetup
    {
        const string ScenePath = "Assets/SPZRuntimeViewer/Scenes/SPZRuntimeTest.unity";
        const string MobileRendererPath = "Assets/Settings/Mobile_Renderer.asset";

        static SPZRuntimeViewerSetup()
        {
            EditorApplication.delayCall += Configure;
        }

        public static void Configure()
        {
            EnsureUrpFeature();
            EnsureScene();
        }

        static void EnsureUrpFeature()
        {
            ScriptableRendererData rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(MobileRendererPath);
            if (rendererData == null)
                return;

            Type featureType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("Gsplat.GsplatURPFeature", false))
                .FirstOrDefault(type => type != null);
            if (featureType == null || !typeof(ScriptableRendererFeature).IsAssignableFrom(featureType))
                return; // UnitySplats may still be resolving through Package Manager.

            bool added = false;
            if (!rendererData.rendererFeatures.Any(feature => feature != null && feature.GetType() == featureType))
            {
                ScriptableRendererFeature newFeature = ScriptableObject.CreateInstance(featureType) as ScriptableRendererFeature;
                if (newFeature == null)
                    return;
                newFeature.name = "Gsplat URP Feature (SPZ Runtime Viewer)";
                AssetDatabase.AddObjectToAsset(newFeature, rendererData);
                rendererData.rendererFeatures.Add(newFeature);
                added = true;
            }

            // URP keeps a local-file-ID map beside the feature list so it can restore subassets.
            // Rebuild it after adding through the public list rather than the renderer inspector.
            MethodInfo validateFeatures = typeof(ScriptableRendererData).GetMethod(
                "ValidateRendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic);
            if (validateFeatures != null)
                validateFeatures.Invoke(rendererData, null);
            SerializedObject serializedRenderer = new SerializedObject(rendererData);
            SerializedProperty featureMap = serializedRenderer.FindProperty("m_RendererFeatureMap");
            if (featureMap != null)
            {
                featureMap.ClearArray();
                foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
                {
                    featureMap.InsertArrayElementAtIndex(featureMap.arraySize);
                    long localId = 0;
                    if (feature != null)
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out localId);
                    featureMap.GetArrayElementAtIndex(featureMap.arraySize - 1).longValue = localId;
                }
                serializedRenderer.ApplyModifiedPropertiesWithoutUndo();
            }
            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();
            if (added)
                Debug.Log("SPZ Runtime Viewer: added UnitySplats Gsplat URP Feature to the existing Mobile_Renderer asset.");
        }

        static void EnsureScene()
        {
            if (File.Exists(ScenePath) || !File.Exists("Assets/SPZRuntimeViewer/Scripts/SPZRuntimeLoader.cs"))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            Scene activeScene = SceneManager.GetActiveScene();
            Scene fallbackScene = default;
            bool openedFallback = !activeScene.IsValid() || string.IsNullOrEmpty(activeScene.path);
            if (openedFallback)
            {
                // Batch mode starts with an unsaved, empty scene. Preserve interactive editor
                // sessions that have an untitled scene instead of closing their unsaved work.
                if (!Application.isBatchMode)
                {
                    Debug.LogWarning("SPZ Runtime Viewer setup skipped because the active scene is untitled. Save it, then run Tools > SPZ Runtime Viewer > Recreate URP Feature and Test Scene.");
                    return;
                }
                fallbackScene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Additive);
                SceneManager.SetActiveScene(fallbackScene);
                EditorSceneManager.CloseScene(activeScene, true);
            }
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject cameraObject = new GameObject("SPZ Viewer Camera", typeof(Camera), typeof(AudioListener));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.075f, 0.09f, 0.12f);
            camera.nearClipPlane = 0.02f;
            SPZCameraController cameraController = cameraObject.AddComponent<SPZCameraController>();

            GameObject loaderObject = new GameObject("SPZ Runtime Loader");
            SPZRuntimeLoader loader = loaderObject.AddComponent<SPZRuntimeLoader>();
            SerializedObject serializedLoader = new SerializedObject(loader);
            serializedLoader.FindProperty("viewerCamera").objectReferenceValue = camera;
            serializedLoader.FindProperty("cameraController").objectReferenceValue = cameraController;
            serializedLoader.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorSceneManager.CloseScene(scene, true);
            if (openedFallback && fallbackScene.IsValid())
                EditorSceneManager.CloseScene(fallbackScene, true);
            AssetDatabase.Refresh();
            Debug.Log("SPZ Runtime Viewer: created Assets/SPZRuntimeViewer/Scenes/SPZRuntimeTest.unity.");
        }

        [MenuItem("Tools/SPZ Runtime Viewer/Recreate URP Feature and Test Scene")]
        static void RecreateSetup()
        {
            EnsureUrpFeature();
            if (File.Exists(ScenePath))
            {
                if (!EditorUtility.DisplayDialog("SPZ Runtime Viewer", "Replace the isolated SPZ test scene?", "Replace", "Cancel"))
                    return;
                AssetDatabase.DeleteAsset(ScenePath);
            }
            EnsureScene();
        }

        [MenuItem("Tools/SPZ Runtime Viewer/Build Android APK")]
        public static void BuildAndroidApk()
        {
            BuildAndroidApkAt(Path.GetFullPath("Builds/SPZRuntimeViewer.apk"));
        }

        [MenuItem("Tools/SPZ Runtime Viewer/Build Android APK (OpenGLES3)")]
        public static void BuildAndroidOpenGlesApk()
        {
            // Keep GLES as the project's Android default. On affected Android GPU drivers,
            // UnitySplats' Vulkan GPU radix sort can gradually corrupt the splat draw order.
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            AssetDatabase.SaveAssets();
            BuildAndroidApkAt(Path.GetFullPath("Builds/SPZRuntimeViewer.apk"));
        }

        [MenuItem("Tools/SPZ Runtime Viewer/Build Android OpenGLES Diagnostic APK")]
        public static void BuildAndroidOpenGlesDiagnosticApk()
        {
            GraphicsDeviceType[] previousGraphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            bool previousAutomaticGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            string previousApplicationIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;

            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.spzruntimeviewer.glesdiagnostic");
                PlayerSettings.productName = "SPZ Runtime Viewer GLES Test";
                BuildAndroidApkAt(Path.GetFullPath("Builds/SPZRuntimeViewer-GLES.apk"));
            }
            finally
            {
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, previousGraphicsApis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, previousAutomaticGraphicsApis);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousApplicationIdentifier);
                PlayerSettings.productName = previousProductName;
                AssetDatabase.SaveAssets();
            }
        }

        static void BuildAndroidApkAt(string output)
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogError("SPZ test scene was not found. Wait for setup or use Tools > SPZ Runtime Viewer > Recreate URP Feature and Test Scene.");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result == BuildResult.Succeeded)
            {
                ulong apkBytes = File.Exists(output) ? (ulong)new FileInfo(output).Length : report.summary.totalSize;
                Debug.Log($"SPZ Runtime Viewer APK built: {output} ({apkBytes / (1024f * 1024f):F1} MB)");
            }
            else
            {
                Debug.LogError($"SPZ Runtime Viewer APK build ended with {report.summary.result}. See Build Report for details.");
            }
        }

        public static void VerifySampleSpzDecode()
        {
            string path = Path.GetFullPath("Assets/SPZRuntimeViewer/Samples/sample.spz");
            GsplatAsset asset = null;
            try
            {
                asset = GsplatRuntimeLoader.LoadFile(path, CompressionMode.Spark);
                Debug.Log($"SPZ sample decoded successfully: {asset.SplatCount:N0} splats, SH degree {asset.SHBands}, bounds {asset.Bounds}.");
            }
            finally
            {
                if (asset != null)
                    UnityEngine.Object.DestroyImmediate(asset);
            }
        }
    }
}
#endif
