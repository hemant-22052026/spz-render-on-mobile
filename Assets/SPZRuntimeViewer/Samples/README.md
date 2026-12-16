# SPZ Runtime Viewer

This isolated proof of concept loads an SPZ only after a user chooses a file. It uses UnitySplats 2.2.0 (tag `v2.2.0`, commit `45fbc1363646e3061a84cc2ae3de13d757e4f70f`) with Spark packing and Unity.WebP 0.3.22. SPZ is decoded directly; no PLY conversion or asset import is used.

On Android or iOS, tap **Choose SPZ from storage** to open the system document picker, then select a `.spz` file. The app copies the selected document into its cache while decoding, so it does not need broad storage permission. In the Editor, the same button opens a file selection dialog. The screen-sized controls can be hidden to make room for viewing; drag below the panel to orbit and pinch to zoom.

`sample.spz` is a 1,997,316-byte CC0 cat test model from [SharedTestModels](https://github.com/raymondyfei/SharedTestModels), included with its CC0 license in this folder. It stays a project-side sample and is not referenced by the viewer scene or packaged into the APK.

## Supply a sample file

The configurable filename defaults to `sample.spz`. Copy `Assets/SPZRuntimeViewer/Samples/sample.spz` to `Application.persistentDataPath`, shown in the test UI. For this project's current Android application ID (`com.UnityTechnologies.com.unity.template.urpblank`), the usual device path is:

```text
/storage/emulated/0/Android/data/com.UnityTechnologies.com.unity.template.urpblank/files/sample.spz
```

With USB debugging and Android platform tools installed, copy it after installing the APK:

```powershell
adb push .\Assets\SPZRuntimeViewer\Samples\sample.spz /sdcard/Android/data/com.UnityTechnologies.com.unity.template.urpblank/files/sample.spz
```

Android versions and devices may restrict direct access to `Android/data`. Android Studio's **Device Explorer** can also copy the file into the app's `files` directory. The application does not request broad storage access or bundle a large sample into the APK. Change `fileName` on the `SPZ Runtime Loader` component to use another name.

## Open and build

Open `Assets/SPZRuntimeViewer/Scenes/SPZRuntimeTest.unity` in Unity 6000.3.22f1 and enter Play mode. The setup utility adds the `Gsplat URP Feature` to the existing `Assets/Settings/Mobile_Renderer.asset` without clearing its current renderer features. It leaves the existing game scene and build-scene list alone.

Use **Tools > SPZ Runtime Viewer > Build Android APK** to build a proof APK from the viewer scene only. Output is `Builds/SPZRuntimeViewer.apk`. This menu build does not change the project's normal build scene list or the Android startup scene. Install with:

```powershell
adb install -r .\Builds\SPZRuntimeViewer.apk
```

## Controls and behavior

- Tap **Choose SPZ from storage** to select a phone file, or **Load from app folder** to decode the configured filename from `Application.persistentDataPath`.
- The Android picker stages the chosen document in the app cache and removes the temporary copy after decoding.
- Use the left on-screen stick to move and the right stick to look around. In the Editor, use WASD to move, Q/E to move vertically, and right-drag to look.
- Adjust movement speed from 1x to 5x with the viewer slider, then press **Apply speed setting** to save it across app launches on Android and iOS.
- Tap **Unload** to detach the asset, destroy the renderer, and destroy the runtime asset.
- The UI reports file size, decode duration, GPU upload duration, time until the first post-upload frame, splat count, FPS, and Unity's approximate allocated CPU memory.
- The local file path uses `GsplatRuntimeLoader.LoadFile(path, CompressionMode.Spark)` to avoid an extra full-file byte array. A future HTTP loader can read with `UnityWebRequest` and call `GsplatRuntimeLoader.Load(bytes, GsplatFileFormat.Spz, CompressionMode.Spark)`.

The package decoder and Unity object creation run on Unity's main thread. Large SPZ decode can therefore pause input briefly; GPU upload is asynchronous. `Profiler.GetTotalAllocatedMemoryLong()` is Unity allocated memory, not process RSS. Unity does not expose portable per-renderer GPU memory accounting here, so GPU memory is not reported. The post-upload frame time is a practical visibility milestone, not a GPU fence measurement.

## Android graphics API

The project currently lists Vulkan before OpenGL ES and uses the Mobile URP renderer. The package chooses the GPU radix path where Vulkan device features allow it and falls back to its CPU sorting path when needed. To test the OpenGL ES fallback, open **Project Settings > Player > Android > Other Settings > Rendering**, turn off **Auto Graphics API**, remove Vulkan from the list, and leave **OpenGLES3**. UnitySplats requires OpenGL ES 3.1 or newer. Restore Vulkan afterward if desired. Graphics API changes affect subsequent project builds.

## Measurement record

The sample decoded successfully in the Unity 6000.3.22f1 Editor through `GsplatRuntimeLoader.LoadFile`: 105,128 splats, SH degree 3, bounds center `(-0.01, 0.00, 0.00)` and extents `(0.60, 0.90, 0.90)`. The Android APK build also succeeded. No Android device is available in the implementation environment, so Android rendering, touch behavior, install, FPS, device memory, GPU memory, and repeated load/unload measurements remain unverified. The in-app figures should be recorded from the target phone.
