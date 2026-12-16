using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Gsplat;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SPZRuntimeViewer
{
    /// <summary>Loads one SPZ on demand from persistentDataPath and owns its runtime resources.</summary>
    public sealed class SPZRuntimeLoader : MonoBehaviour
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern void SPZOpenDocumentPicker(string unityObjectName);
#endif
        [SerializeField] string fileName = "sample.spz";
        [SerializeField] Camera viewerCamera;
        [SerializeField] SPZCameraController cameraController;

        GsplatAsset runtimeAsset;
        GsplatRenderer runtimeRenderer;
        Coroutine loadRoutine;
        string status = "Ready. Choose an SPZ file from storage or load from the app folder.";
        string error;
        string sourceDescription = "App folder";
        bool loading;
        bool pickerOpen;
        bool controlsCollapsed;
        float decodeSeconds;
        float uploadSeconds;
        float visibleSeconds;
        long fileBytes;
        uint loadedSplats;
        float fps;
        int fpsFrames;
        float fpsTime;
        float portraitPeakFps;
        float landscapePeakFps;
        int requestedRefreshRate;
        Vector2 controlsScroll;
        float pendingMoveSpeedMultiplier = 1f;
        bool moveSpeedSettingInitialized;
        string moveSpeedSettingMessage;
        static Rect controlsRect;

        [System.Serializable]
        sealed class PickerResult
        {
            public string path;
            public string displayName;
            public string error;
            public bool cancelled;
        }

        public static bool IsPointerOverControls(Vector2 bottomLeftPosition)
        {
            Vector2 topLeftPosition = new Vector2(bottomLeftPosition.x, Screen.height - bottomLeftPosition.y);
            return controlsRect.Contains(topLeftPosition);
        }

        void Awake()
        {
#if UNITY_ANDROID || UNITY_IOS
            Screen.autorotateToPortrait = true;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;

            // Unity defaults mobile players to 30 FPS when no target is specified.
            // Match the device refresh rate so the viewer can expose its real headroom.
            float refreshRate = (float)Screen.currentResolution.refreshRateRatio.value;
            if (refreshRate > 0f)
            {
                requestedRefreshRate = Mathf.RoundToInt(refreshRate);
                Application.targetFrameRate = requestedRefreshRate;
            }
#endif
        }

        public string FileName
        {
            get => fileName;
            set => fileName = Path.GetFileName(value ?? "sample.spz");
        }

        void Update()
        {
            fpsFrames++;
            fpsTime += Time.unscaledDeltaTime;
            if (fpsTime >= 0.5f)
            {
                fps = fpsFrames / fpsTime;
                if (Screen.width > Screen.height)
                    landscapePeakFps = Mathf.Max(landscapePeakFps, fps);
                else
                    portraitPeakFps = Mathf.Max(portraitPeakFps, fps);
                fpsFrames = 0;
                fpsTime = 0f;
            }
        }

        public void Load()
        {
            if (loading)
                return;
            if (runtimeAsset != null)
                Unload();
            error = null;
            string path = Path.Combine(Application.persistentDataPath, fileName);
            loadRoutine = StartCoroutine(LoadRoutine(path, fileName, "App folder", false));
        }

        public void ChooseSpzFile()
        {
            if (loading || pickerOpen)
                return;

#if UNITY_EDITOR
            string selectedPath = EditorUtility.OpenFilePanel("Choose an SPZ file", string.Empty, "spz");
            if (!string.IsNullOrEmpty(selectedPath))
                BeginLoadingPath(selectedPath, Path.GetFileName(selectedPath), "Selected file", false);
#elif UNITY_ANDROID
            error = null;
            pickerOpen = true;
            status = "Choose a .spz file from Android storage...";
            try
            {
                using (AndroidJavaClass picker = new AndroidJavaClass("com.spzruntimeviewer.SPZFilePicker"))
                    picker.CallStatic("open", gameObject.name);
            }
            catch (Exception exception)
            {
                pickerOpen = false;
                error = "Could not open Android file picker: " + exception.Message;
                status = "Choose a file to try again.";
            }
#elif UNITY_IOS && !UNITY_EDITOR
            error = null;
            pickerOpen = true;
            status = "Choose a .spz file from iOS Files...";
            try
            {
                SPZOpenDocumentPicker(gameObject.name);
            }
            catch (Exception exception)
            {
                pickerOpen = false;
                error = "Could not open iOS file picker: " + exception.Message;
                status = "Choose a file to try again.";
            }
#else
            error = "The system file picker is available in the Editor, Android, and iOS.";
            status = "Choose a file to try again.";
#endif
        }

        // Called from the Android document picker through UnitySendMessage.
        public void OnSpzPickerResult(string json)
        {
            pickerOpen = false;
            PickerResult result;
            try
            {
                result = JsonUtility.FromJson<PickerResult>(json);
            }
            catch (Exception exception)
            {
                error = "Could not read the file picker result: " + exception.Message;
                status = "Choose a file to try again.";
                return;
            }

            if (result == null)
            {
                error = "The file picker returned an empty result.";
                status = "Choose a file to try again.";
                return;
            }
            if (result.cancelled)
            {
                status = "No file selected.";
                return;
            }
            if (!string.IsNullOrEmpty(result.error))
            {
                error = result.error;
                status = "Choose an SPZ file to try again.";
                return;
            }

#if UNITY_IOS && !UNITY_EDITOR
            BeginLoadingPath(result.path, result.displayName, "iOS Files", true);
#else
            BeginLoadingPath(result.path, result.displayName, "Android storage", true);
#endif
        }

        void BeginLoadingPath(string path, string displayName, string source, bool deleteAfterLoad)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            if (runtimeAsset != null)
                Unload();
            error = null;
            fileName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileName(path) : Path.GetFileName(displayName);
            sourceDescription = source;
            loadRoutine = StartCoroutine(LoadRoutine(path, fileName, source, deleteAfterLoad));
        }

        /// <summary>
        /// Entry point for a future UnityWebRequest transport: pass its downloaded SPZ bytes here.
        /// The caller should release its byte[] reference after this call when it no longer needs it.
        /// </summary>
        public void LoadDownloadedSpz(byte[] bytes)
        {
            if (loading || bytes == null || bytes.Length == 0)
                return;
            if (runtimeAsset != null)
                Unload();
            error = null;
            loadRoutine = StartCoroutine(LoadDownloadedRoutine(bytes));
        }

        public void Unload()
        {
            if (loadRoutine != null)
            {
                StopCoroutine(loadRoutine);
                loadRoutine = null;
            }
            loading = false;

            if (runtimeRenderer != null)
            {
                // UnitySplats requires detaching the runtime asset before destroying it.
                runtimeRenderer.GsplatAsset = null;
                runtimeRenderer.enabled = false;
                Destroy(runtimeRenderer.gameObject);
                runtimeRenderer = null;
            }
            if (runtimeAsset != null)
            {
                Destroy(runtimeAsset);
                runtimeAsset = null;
            }

            loadedSplats = 0;
            decodeSeconds = uploadSeconds = visibleSeconds = 0f;
            fileBytes = 0;
            status = "Unloaded. Ready to load another SPZ.";
            if (cameraController != null)
                cameraController.ResetView();
        }

        IEnumerator LoadRoutine(string path, string displayName, string source, bool deleteAfterLoad)
        {
            loading = true;
            status = $"Checking {displayName}...";
            if (!File.Exists(path))
            {
                loading = false;
                error = $"Could not find {displayName}. Choose the file again or copy it into the app folder.";
                status = "Load failed.";
                DeleteTemporaryFile(path, deleteAfterLoad);
                yield break;
            }

            fileBytes = new FileInfo(path).Length;
            Stopwatch total = Stopwatch.StartNew();
            yield return null; // Give the UI one frame to show the loading state.

            status = "Decoding SPZ (Spark packed)...";
            Stopwatch decode = Stopwatch.StartNew();
            try
            {
                // The package decodes on Unity's main thread and reads directly from the path,
                // avoiding an extra full-file byte[] copy for the local-file path.
                runtimeAsset = GsplatRuntimeLoader.LoadFile(path, CompressionMode.Spark);
                DeleteTemporaryFile(path, deleteAfterLoad);
                decode.Stop();
                decodeSeconds = (float)decode.Elapsed.TotalSeconds;
                loadedSplats = runtimeAsset.SplatCount;
                AttachRenderer();

            }
            catch (Exception exception)
            {
                error = exception.Message;
                status = "Load failed.";
                CleanupRuntimeObjects();
                DeleteTemporaryFile(path, deleteAfterLoad);
                loading = false;
                loadRoutine = null;
                yield break;
            }

            status = "Uploading to GPU...";
            yield return UploadAndFinish(total);
        }

        IEnumerator LoadDownloadedRoutine(byte[] bytes)
        {
            loading = true;
            status = "Decoding downloaded SPZ (Spark packed)…";
            fileBytes = bytes.LongLength;
            Stopwatch total = Stopwatch.StartNew();
            yield return null;

            Stopwatch decode = Stopwatch.StartNew();
            try
            {
                runtimeAsset = GsplatRuntimeLoader.Load(bytes, GsplatFileFormat.Spz, CompressionMode.Spark);
                decode.Stop();
                decodeSeconds = (float)decode.Elapsed.TotalSeconds;
                loadedSplats = runtimeAsset.SplatCount;
                AttachRenderer();
                bytes = null;
            }
            catch (Exception exception)
            {
                error = exception.GetBaseException().Message;
                status = "Load failed.";
                CleanupRuntimeObjects();
                loading = false;
                loadRoutine = null;
                yield break;
            }

            yield return UploadAndFinish(total);
        }

        void AttachRenderer()
        {
            GameObject rendererObject = new GameObject("Runtime SPZ GsplatRenderer");
            runtimeRenderer = rendererObject.AddComponent<GsplatRenderer>();
            runtimeRenderer.AsyncUpload = true;
            runtimeRenderer.RenderBeforeUploadComplete = false;
            runtimeRenderer.GsplatAsset = runtimeAsset;

            if (viewerCamera != null && runtimeAsset.Bounds.size.sqrMagnitude > 0.0001f)
            {
                runtimeRenderer.transform.position = -runtimeAsset.Bounds.center;
                if (cameraController != null)
                    cameraController.FrameBounds(runtimeAsset.Bounds);
            }
        }

        static void DeleteTemporaryFile(string path, bool shouldDelete)
        {
            if (!shouldDelete || string.IsNullOrEmpty(path))
                return;
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogWarning($"Could not remove temporary SPZ file: {exception.Message}");
            }
        }

        IEnumerator UploadAndFinish(Stopwatch total)
        {
            status = "Uploading to GPU...";
            Stopwatch upload = Stopwatch.StartNew();
            while (runtimeRenderer != null &&
                   (runtimeRenderer.GsplatResource == null || !runtimeRenderer.GsplatResource.UploadTask.IsCompleted))
            {
                yield return null;
            }
            upload.Stop();
            uploadSeconds = (float)upload.Elapsed.TotalSeconds;

            bool uploadSucceeded = false;
            try
            {
                if (runtimeRenderer == null || runtimeRenderer.GsplatResource == null)
                    throw new InvalidOperationException("The renderer did not create a GPU resource.");
                runtimeRenderer.GsplatResource.UploadTask.GetAwaiter().GetResult();
                uploadSucceeded = true;
            }
            catch (Exception exception)
            {
                error = exception.GetBaseException().Message;
                status = "Load failed.";
                CleanupRuntimeObjects();
            }
            if (uploadSucceeded)
            {
                // RenderBeforeUploadComplete is false, so the renderer becomes visible after upload.
                yield return new WaitForEndOfFrame();
                // Start the FPS window after the model is visible so startup frames don't
                // inflate the per-orientation peak with empty-scene performance.
                fps = 0f;
                fpsFrames = 0;
                fpsTime = 0f;
                portraitPeakFps = 0f;
                landscapePeakFps = 0f;
                total.Stop();
                visibleSeconds = (float)total.Elapsed.TotalSeconds;
                status = "SPZ loaded and ready.";
            }
            loading = false;
            loadRoutine = null;
        }

        void CleanupRuntimeObjects()
        {
            if (runtimeRenderer != null)
            {
                runtimeRenderer.GsplatAsset = null;
                runtimeRenderer.enabled = false;
                Destroy(runtimeRenderer.gameObject);
                runtimeRenderer = null;
            }
            if (runtimeAsset != null)
            {
                Destroy(runtimeAsset);
                runtimeAsset = null;
            }
            loadedSplats = 0;
        }

        void OnGUI()
        {
            float margin = Mathf.Clamp(Screen.width * 0.025f, 10f, 24f);
            float width = Mathf.Max(180f, Screen.width - margin * 2f);
            float maxHeight = Mathf.Max(120f, Screen.height - margin * 2f);
            float fontScale = Mathf.Clamp(Screen.width / 430f, 0.85f, 1.45f);
            controlsRect = new Rect(margin, margin, width, controlsCollapsed ? 52f : Mathf.Min(maxHeight, 390f));

            GUILayout.BeginArea(controlsRect, GUI.skin.box);
            if (controlsCollapsed)
            {
                if (GUILayout.Button("SPZ Viewer - Show controls", GUILayout.Height(42f)))
                    controlsCollapsed = false;
                GUILayout.EndArea();
                return;
            }

            controlsScroll = GUILayout.BeginScrollView(controlsScroll, GUILayout.Height(controlsRect.height - 12f));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("SPZ Runtime Viewer", HeaderStyle(fontScale));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Hide", GUILayout.Width(Mathf.Max(60f, 72f * fontScale)), GUILayout.Height(34f * fontScale)))
                controlsCollapsed = true;
            GUILayout.EndHorizontal();

            GUILayout.Label($"Selected: {fileName} | {sourceDescription}", BodyStyle(fontScale));

            GUI.enabled = !loading && !pickerOpen;
            if (GUILayout.Button(pickerOpen ? "Opening file picker..." : "Choose SPZ from storage", ButtonStyle(fontScale),
                    GUILayout.Height(Mathf.Clamp(48f * fontScale, 48f, 64f))))
                ChooseSpzFile();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Load from app folder", ButtonStyle(fontScale), GUILayout.Height(Mathf.Clamp(42f * fontScale, 42f, 58f))))
                Load();
            GUI.enabled = runtimeAsset != null || loading;
            if (GUILayout.Button("Unload", ButtonStyle(fontScale), GUILayout.Height(Mathf.Clamp(42f * fontScale, 42f, 58f))))
                Unload();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            if (cameraController != null)
            {
                if (!moveSpeedSettingInitialized)
                {
                    pendingMoveSpeedMultiplier = cameraController.MoveSpeedMultiplier;
                    moveSpeedSettingInitialized = true;
                }

                GUILayout.Label($"Movement speed: {pendingMoveSpeedMultiplier:F1}x (up to 5x)", BodyStyle(fontScale));
                pendingMoveSpeedMultiplier = GUILayout.HorizontalSlider(pendingMoveSpeedMultiplier, 1f, 5f,
                    GUILayout.Height(Mathf.Max(24f, 28f * fontScale)));
                pendingMoveSpeedMultiplier = Mathf.Round(pendingMoveSpeedMultiplier * 10f) / 10f;

                GUI.enabled = !Mathf.Approximately(pendingMoveSpeedMultiplier, cameraController.MoveSpeedMultiplier);
                if (GUILayout.Button("Apply speed setting", ButtonStyle(fontScale),
                        GUILayout.Height(Mathf.Clamp(40f * fontScale, 40f, 56f))))
                {
                    cameraController.ApplyMoveSpeedMultiplier(pendingMoveSpeedMultiplier);
                    moveSpeedSettingMessage = "Speed setting saved.";
                }
                GUI.enabled = true;
                GUILayout.Label($"Current speed: {cameraController.MoveSpeedMultiplier:F1}x" +
                    (string.IsNullOrEmpty(moveSpeedSettingMessage) ? string.Empty : " | " + moveSpeedSettingMessage), SmallStyle(fontScale));
            }

            GUILayout.Label((loading || pickerOpen ? "Loading...  " : "") + status, BodyStyle(fontScale));
            if (!string.IsNullOrEmpty(error))
                GUILayout.Label(error, ErrorStyle(fontScale));
            if (runtimeAsset != null)
            {
                GUILayout.Label($"File {FormatBytes(fileBytes)} | {loadedSplats:N0} splats | {fps:F0} FPS now", BodyStyle(fontScale));
                GUILayout.Label($"Peak portrait/landscape: {portraitPeakFps:F0}/{landscapePeakFps:F0} FPS" +
                    (requestedRefreshRate > 0 ? $" | target {requestedRefreshRate}" : string.Empty), BodyStyle(fontScale));
                GUILayout.Label($"Decode {decodeSeconds:F2}s | Upload {uploadSeconds:F2}s | Visible {visibleSeconds:F2}s", BodyStyle(fontScale));
                GUILayout.Label($"Unity allocated CPU memory ~ {FormatBytes(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong())}", SmallStyle(fontScale));
            }
            GUILayout.Label("Left stick: move | Right stick: look | UP/DOWN: vertical movement", SmallStyle(fontScale));
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        static GUIStyle HeaderStyle(float scale)
        {
            GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(23f * scale), fontStyle = FontStyle.Bold };
            return style;
        }

        static GUIStyle BodyStyle(float scale)
        {
            return new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(17f * scale), wordWrap = true };
        }

        static GUIStyle SmallStyle(float scale)
        {
            return new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(14f * scale), wordWrap = true };
        }

        static GUIStyle ButtonStyle(float scale)
        {
            return new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17f * scale), wordWrap = true };
        }

        static GUIStyle ErrorStyle(float scale)
        {
            GUIStyle style = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = Mathf.RoundToInt(16f * scale) };
            style.normal.textColor = new Color(1f, 0.45f, 0.4f);
            return style;
        }

        static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024f:F1} KB";
            if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024f * 1024f):F1} MB";
            return $"{bytes / (1024f * 1024f * 1024f):F2} GB";
        }

        void OnDestroy()
        {
            CleanupRuntimeObjects();
        }
    }
}
