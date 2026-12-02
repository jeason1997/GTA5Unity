using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static partial class StageOneEditorCheck
{
    private const string Active = "GTA5Unity.EditorCheck.Active";
    private const string Stopping = "GTA5Unity.EditorCheck.Stopping";
    private const string Result = "GTA5Unity.EditorCheck.Result";
    private const string Deadline = "GTA5Unity.EditorCheck.Deadline";
    private const string Native = "GTA5Unity.EditorCheck.Native";
    private const string NativeSky = "GTA5Unity.EditorCheck.NativeSky";
    private static double firstFrameTime;
    private static int firstCount;
    private static Color32[] firstView;
    private static int menuPhase;
    private static Vector3 worldPosition;
    private static Quaternion worldRotation;
    private static int reloadFrame;
    private static bool originalMods;
    private static bool originalDlc;
    private static string originalDlcLevel;
    private static int selectionAttempt;
    private static int nativeCheckPhase;
    private static Color32[] waterOn;
    private static int waterDraws;
    private static Color32[] countrysideDay;
    private static Color32[] overlayBase;
    private static Color32[] shadedWorld;
    private static int shadowDraws;
    private static Color32[] nightLightsOn;
    private static int nightLightDraws;
    private static Color32[] cloudOn;
    private static int skyCheckPhase;

    static StageOneEditorCheck()
    {
        if (Application.isBatchMode) EditorApplication.update += Tick;
    }

    public static void Start() => Start(false);

    public static void StartNative() => Start(true);

    public static void StartNativeSky() => Start(true, true);
    public static void StartRoadSampling()
    {
        Start(true, parity: true);
        SessionState.SetBool("GTA5Unity.EditorCheck.RoadSampling", true);
    }

    public static void StartLegacyRoadSampling()
    {
        Start(false, parity: true);
        SessionState.SetBool("GTA5Unity.EditorCheck.RoadSampling", true);
    }
    public static void StartLegacySky() => Start(false, true);
    public static void StartRendererSwitch()
    {
        Start(false, parity: true);
        SessionState.SetBool(RendererSwitchCheck, true);
    }

    public static void StartDowntownRendererSwitch()
    {
        StartRendererSwitch();
        SessionState.SetBool(DowntownRendererSwitchCheck, true);
    }

    public static void StartWorldRendererSwitch()
    {
        StartDowntownRendererSwitch();
        SessionState.SetBool(WorldRendererSwitchCheck, true);
        SessionState.SetFloat(Deadline, (float)EditorApplication.timeSinceStartup + 320);
    }

    public static void StartColdLegacyRendererSwitch()
    {
        Start(true, parity: true);
        SessionState.SetBool(ColdLegacyRendererSwitchCheck, true);
    }
    public static void StartNativePan() => StartPan(true);
    public static void StartLegacyPan() => StartPan(false);
    private static void StartPan(bool native)
    {
        Start(native, parity: true);
        SessionState.SetBool(PanCheck, true);
    }
    public static void StartNativePier() => StartPier(true);
    public static void StartLegacyPier() => StartPier(false);
    private static void StartPier(bool native)
    {
        Start(native, parity: true);
        SessionState.SetBool(PierCheck, true);
    }

    private static void Start(bool native, bool sky = false, bool parity = false)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run Tools/VerifyStage1.ps1 to start a background verification session.");
        EditorSceneManager.OpenScene("Assets/Scenes/CodeWalkerMap.unity");
        var viewer = UnityEngine.Object.FindFirstObjectByType<CodeWalkerWorldView>();
        if (viewer == null) throw new InvalidOperationException("The scene has no CodeWalker world view.");
        var settings = new SerializedObject(viewer);
        settings.FindProperty("unityWorldRendering").boolValue = native;
        settings.ApplyModifiedPropertiesWithoutUndo();
        SessionState.SetBool(Active, true);
        SessionState.SetBool(Stopping, false);
        SessionState.SetBool(Native, native);
        SessionState.SetBool(NativeSky, sky);
        SessionState.SetBool(VisualParity, parity);
        SessionState.SetBool("GTA5Unity.EditorCheck.RoadSampling", false);
        SessionState.SetBool(PierCheck, false);
        SessionState.SetBool(PanCheck, false);
        SessionState.SetBool(RendererSwitchCheck, false);
        SessionState.SetBool(DowntownRendererSwitchCheck, false);
        SessionState.SetBool(WorldRendererSwitchCheck, false);
        SessionState.SetBool(ColdLegacyRendererSwitchCheck, false);
        SessionState.SetFloat(Deadline, (float)EditorApplication.timeSinceStartup + (native ? 340 : 240));
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(Active, false)) return;
        if (SessionState.GetBool(Stopping, false))
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            SessionState.SetBool(Active, false);
            EditorApplication.Exit(SessionState.GetInt(Result, 1));
            return;
        }
        try
        {
            if (EditorApplication.timeSinceStartup > SessionState.GetFloat(Deadline, 0))
                throw new TimeoutException("No live camera output before timeout.");
            if (!EditorApplication.isPlaying || Camera.main == null) return;
            var viewer = Camera.main.GetComponent<CodeWalkerWorldView>();
            if (viewer == null) throw new InvalidOperationException("The scene has no CodeWalker world view.");
            if (viewer.Failure != null) throw new InvalidOperationException(viewer.Failure);
            bool native = SessionState.GetBool(Native, false);
            if (SessionState.GetBool(VisualParity, false))
            {
                if (SessionState.GetBool("GTA5Unity.EditorCheck.RoadSampling", false))
                {
                    CheckRoadSampling(viewer);
                    return;
                }
                if (SessionState.GetBool(ColdLegacyRendererSwitchCheck, false))
                {
                    CheckColdLegacyRendererSwitch(viewer);
                    return;
                }
                if (SessionState.GetBool(RendererSwitchCheck, false))
                {
                    CheckRendererSwitch(viewer);
                    return;
                }
                if (SessionState.GetBool(PanCheck, false))
                {
                    CheckPan(viewer, native);
                    return;
                }
                if (SessionState.GetBool(PierCheck, false))
                {
                    CheckPier(viewer, native);
                    return;
                }
                CheckVisualParity(viewer, native);
                return;
            }
            if (native) Camera.main.aspect = 16f / 9f;
            if (native && nativeCheckPhase < 14 && viewer.LegacyGraphicsActive)
                throw new InvalidDataException("Native verification also initialized the legacy graphics device.");
            if (SessionState.GetBool(NativeSky, false))
            {
                CheckClouds(viewer, native);
                return;
            }
            if (nativeCheckPhase != 0)
            {
                CheckNativeWater(viewer);
                return;
            }
            if (menuPhase != 0)
            {
                CheckViewModes(viewer);
                return;
            }
            if (viewer.VisibleMapCount < 1 || (native
                ? viewer.UnityWorldDrawCount < 50 || viewer.UnityTexturedDrawCount < 50
                : viewer.GeometryCount < 150 || viewer.LoadedTextures < 30)) return;
            if (firstFrameTime == 0)
            {
                firstFrameTime = EditorApplication.timeSinceStartup;
                firstCount = viewer.FramesPresented;
            }
            if (EditorApplication.timeSinceStartup - firstFrameTime < 12 || viewer.FramesPresented <= firstCount + 5) return;
            string name = firstView == null ? "Downtown" : "SecondView";
            if (native) name = "Native-" + name;
            var pixels = Capture(Camera.main, name);
            Debug.Log($"CodeWalker {name}: {viewer.VisibleMapCount} YMAPs, {viewer.GeometryCount} geometries, {viewer.LoadedTextures} textures, {viewer.FramesPresented} frames.");
            if (native)
            {
                int colorful = 0;
                for (int i = 0; i < pixels.Length; i += 16)
                {
                    var pixel = pixels[i];
                    int max = Math.Max(pixel.r, Math.Max(pixel.g, pixel.b));
                    int min = Math.Min(pixel.r, Math.Min(pixel.g, pixel.b));
                    if (max >= 45 && max - min >= 14) colorful++;
                }
                if (colorful < pixels.Length / 160)
                    throw new InvalidDataException("Native world capture lacks visible diffuse color.");
                Debug.Log($"UNITY_NATIVE_WORLD_DRAW {name} {viewer.UnityWorldDrawCount} draws, " +
                    $"{viewer.UnityTexturedDrawCount} textured, {viewer.UnityTransparentDrawCount} transparent, " +
                    $"{viewer.UnityNormalMappedDrawCount} normal mapped, " +
                    $"{viewer.UnityTerrainDrawCount} layered terrain, {viewer.UnityCloudDrawCount} cloud draws, {colorful} colorful samples");
                if (viewer.UnityNormalMappedDrawCount == 0)
                    throw new InvalidDataException("No world geometry used original normal textures.");
            }
            if (firstView == null)
            {
                firstView = pixels;
                Camera.main.transform.position += new Vector3(130, -35, 95);
                Camera.main.transform.Rotate(0, 42, 0, Space.World);
                firstFrameTime = EditorApplication.timeSinceStartup;
                firstCount = viewer.FramesPresented;
                return;
            }
            long difference = 0;
            for (int i = 0; i < pixels.Length; i += 16)
                difference += Math.Abs(pixels[i].r - firstView[i].r) + Math.Abs(pixels[i].g - firstView[i].g) + Math.Abs(pixels[i].b - firstView[i].b);
            if (difference / (pixels.Length / 16 * 3) < (native ? 3 : 10))
                throw new InvalidDataException("Changing the scene camera did not change the rendered world.");
            if (native)
            {
                Debug.Log("UNITY_NATIVE_WORLD_CAPTURE");
                Camera.main.transform.SetPositionAndRotation(new Vector3(-1880, 160, -1590),
                    Quaternion.LookRotation(new Vector3(1, -0.38f, 0.14f)));
                firstFrameTime = EditorApplication.timeSinceStartup;
                firstCount = viewer.FramesPresented;
                nativeCheckPhase = 1;
                return;
            }
            Debug.Log("STAGE1_EDITOR_CAPTURE " + typeof(CodeWalker.Rendering.Renderer).Assembly.FullName);
            worldPosition = viewer.transform.position;
            worldRotation = viewer.transform.rotation;
            SetViewMode(viewer, "Ymaps");
            menuPhase = 1;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Stop(1);
        }
    }

    private const BindingFlags ViewerMembers = BindingFlags.NonPublic | BindingFlags.Instance;

    private static void CheckClouds(CodeWalkerWorldView viewer, bool native)
    {
        var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
            .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        if (renderer?.clouds?.HatManager == null || viewer.FramesPresented == 0) return;
        double now = EditorApplication.timeSinceStartup;
        string backend = native ? "Native" : "Legacy";
        int draws = native ? viewer.UnityCloudDrawCount : renderer.CloudDrawCount;
        if (skyCheckPhase > 0)
        {
            if (now - firstFrameTime < 3) return;
            if (skyCheckPhase == 1)
            {
                if (draws == 0 && now - firstFrameTime < 20) return;
                if (draws == 0)
                    throw new InvalidDataException("The contrail fragment submitted no geometry.");
                Debug.Log($"SKY_CONTRAIL_CAPTURE {backend}: {draws} draws");
                renderer.SetTimeOfDay(12);
                skyCheckPhase++;
                firstFrameTime = now;
                return;
            }
            if (skyCheckPhase == 2)
            {
                Capture(Camera.main, backend + "-Noon");
                renderer.SetTimeOfDay(19.5f);
                skyCheckPhase++;
                firstFrameTime = now;
                return;
            }
            if (skyCheckPhase == 3)
            {
                skyCheckPhase++;
                Capture(Camera.main, backend + "-Dusk");
                if (native) Debug.Log($"DUSK_SHADOW 19:30 draws={viewer.UnityShadowDrawCount} lights={viewer.UnityLocalLightCount}");
                renderer.SetTimeOfDay(19.99f);
                firstFrameTime = now;
                return;
            }
            if (skyCheckPhase == 4)
            {
                if (native && viewer.UnityShadowDrawCount == 0)
                    throw new InvalidDataException("Shadow geometry must still be submitted below the old cutoff.");
                if (native && viewer.UnityLocalLightCount == 0)
                    throw new InvalidDataException("Local lights must already be present before distant night lights turn on.");
                if (native) Debug.Log($"DUSK_SHADOW Before20 draws={viewer.UnityShadowDrawCount} lights={viewer.UnityLocalLightCount}");
                Capture(Camera.main, backend + "-Dusk-Before20");
                renderer.SetTimeOfDay(20.01f);
                skyCheckPhase++;
                firstFrameTime = now;
                return;
            }
            if (skyCheckPhase == 5)
            {
                if (native && viewer.UnityShadowDrawCount == 0)
                    throw new InvalidDataException("The shadow map must remain active at the horizon.");
                if (native && viewer.UnityLocalLightCount == 0)
                    throw new InvalidDataException("Local lights must remain present after distant night lights turn on.");
                if (native) Debug.Log($"DUSK_SHADOW After20 draws={viewer.UnityShadowDrawCount} lights={viewer.UnityLocalLightCount}");
                Capture(Camera.main, backend + "-Dusk-After20");
                skyCheckPhase++;
            }
            if (skyCheckPhase == 6)
            {
                renderer.renderclouds = false;
                renderer.timerunning = false;
                renderer.SetTimeOfDay(23);
                skyCheckPhase++;
                firstFrameTime = now;
                return;
            }
            if (skyCheckPhase == 7)
            {
                var moon = renderer.WorldLights.CurrentMoonDir;
                viewer.transform.rotation = Quaternion.LookRotation(new Vector3(moon.X, moon.Z, moon.Y));
                skyCheckPhase++;
                firstFrameTime = now;
                return;
            }
            Capture(Camera.main, backend + "-Moon");
            Stop(0);
            return;
        }
        if (firstFrameTime == 0)
        {
            if (renderer.individualcloudfrag != "contrails")
                throw new InvalidDataException("The default sky must use the original CodeWalker cloud fragment.");
            renderer.timerunning = false;
            renderer.SetTimeOfDay(6);
            viewer.transform.rotation = Quaternion.LookRotation(new Vector3(0.1f, 0.35f, 1));
            firstFrameTime = now;
            return;
        }
        if (cloudOn != null)
        {
            if (draws != 0 || now - firstFrameTime < 0.5) return;
            var off = Capture(Camera.main, backend + "-Cloud-Off");
            int changed = 0;
            for (int i = 0; i < off.Length; i += 16)
            {
                var a = cloudOn[i];
                var b = off[i];
                if (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 20) changed++;
            }
            if (changed < 50) throw new InvalidDataException("Cloud geometry was submitted but not visible.");
            Debug.Log($"SKY_CLOUD_CAPTURE {backend} {renderer.individualcloudfrag}, {changed} changed samples");
            renderer.individualcloudfrag = "contrails";
            renderer.renderclouds = true;
            firstFrameTime = now;
            skyCheckPhase = 1;
            return;
        }
        if (draws > 0 && now - firstFrameTime > 5)
        {
            cloudOn = Capture(Camera.main, backend + "-Cloud-On");
            renderer.renderclouds = false;
            firstFrameTime = now;
            return;
        }
        if (now - firstFrameTime > 35)
            throw new InvalidDataException("The default cloud layers did not reach the renderer.");
    }

    private static void CheckNativeWater(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented <= firstCount + 5) return;
        if (nativeCheckPhase >= 3)
        {
            CheckNativeAlternateViews(viewer);
            return;
        }
        if (nativeCheckPhase == 1)
        {
            if (EditorApplication.timeSinceStartup - firstFrameTime < 8 ||
                viewer.UnityTexturedDrawCount < 50 || viewer.UnityWaterDrawCount == 0) return;
            waterOn = Capture(Camera.main, "Native-Water-On");
            waterDraws = viewer.UnityWaterDrawCount;
            typeof(CodeWalkerWorldView).GetField("showWater", ViewerMembers).SetValue(viewer, false);
            firstCount = viewer.FramesPresented;
            nativeCheckPhase = 2;
            return;
        }
        if (viewer.UnityWaterDrawCount != 0)
            throw new InvalidDataException("Native water draws remained enabled after toggling water off.");
        var waterOff = Capture(Camera.main, "Native-Water-Off");
        int changed = 0;
        for (int i = 0; i < waterOff.Length; i += 16)
        {
            int distance = Math.Abs(waterOn[i].r - waterOff[i].r) +
                Math.Abs(waterOn[i].g - waterOff[i].g) + Math.Abs(waterOn[i].b - waterOff[i].b);
            if (distance > 30) changed++;
        }
        if (changed < 400) throw new InvalidDataException("Water toggle did not visibly change the coastal view.");
        Debug.Log($"UNITY_NATIVE_WATER_CAPTURE {waterDraws} quads on, 0 off, {changed} changed samples");
        viewer.transform.SetPositionAndRotation(new Vector3(-350, 180, -1180), Quaternion.Euler(10, 0, 0));
        SetViewMode(viewer, "Ymaps");
        firstCount = viewer.FramesPresented;
        firstFrameTime = EditorApplication.timeSinceStartup;
        nativeCheckPhase = 3;
    }

    private static void CheckNativeAlternateViews(CodeWalkerWorldView viewer)
    {
        if (nativeCheckPhase >= 5)
        {
            CheckNativeCountryside(viewer);
            return;
        }
        if (viewer.UnityTexturedDrawCount == 0 || EditorApplication.timeSinceStartup - firstFrameTime < 5) return;
        if (nativeCheckPhase == 3)
        {
            if (viewer.VisibleMapCount == 0) return;
            Capture(Camera.main, "Native-Ymaps");
            Debug.Log($"UNITY_NATIVE_YMAPS_CAPTURE {viewer.VisibleMapCount} maps, {viewer.UnityWorldDrawCount} draws");
            worldPosition = viewer.transform.position;
            worldRotation = viewer.transform.rotation;
            SetViewMode(viewer, "Model");
            typeof(CodeWalkerWorldView).GetField("modelName", ViewerMembers).SetValue(viewer, "adder");
            firstCount = viewer.FramesPresented;
            firstFrameTime = EditorApplication.timeSinceStartup;
            nativeCheckPhase = 4;
            return;
        }
        if (viewer.VisibleMapCount != 0) throw new InvalidDataException("The native model view retained world maps.");
        Capture(Camera.main, "Native-Model");
        Debug.Log($"UNITY_NATIVE_MODEL_CAPTURE {viewer.UnityWorldDrawCount} draws, " +
            $"{viewer.UnityTexturedDrawCount} textured, {viewer.UnityFragmentPartCount} fragment parts");
        if (viewer.UnityFragmentPartCount < 4)
            throw new InvalidDataException("The native vehicle preview did not draw all four wheel parts.");
        SetViewMode(viewer, "World");
        if (viewer.transform.position != worldPosition || viewer.transform.rotation != worldRotation)
            throw new InvalidDataException("The native model view did not restore the camera pose.");
        viewer.transform.SetPositionAndRotation(new Vector3(440, 195, 710),
            Quaternion.LookRotation(new Vector3(0.2f, -0.32f, 1)));
        firstCount = viewer.FramesPresented;
        firstFrameTime = EditorApplication.timeSinceStartup;
        nativeCheckPhase = 5;
    }

    private static void CheckNativeCountryside(CodeWalkerWorldView viewer)
    {
        if (nativeCheckPhase >= 8)
        {
            CheckNativeOverlays(viewer);
            return;
        }
        if (EditorApplication.timeSinceStartup - firstFrameTime < 8) return;
        var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
            .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        if (nativeCheckPhase == 5)
        {
            countrysideDay = Capture(Camera.main, "Native-Countryside");
            Debug.Log($"UNITY_NATIVE_COUNTRYSIDE {viewer.UnityTerrainDrawCount} terrain draws, " +
                $"{viewer.UnityGrassInstanceCount} grass instances");
            if (viewer.UnityTerrainDrawCount == 0)
                throw new InvalidDataException("No layered terrain reached the Unity renderer in the hillside view.");
            if (viewer.UnityGrassInstanceCount == 0)
                throw new InvalidDataException("No grass instances reached the Unity renderer in the hillside view.");
            renderer.rendergrass = false;
            firstCount = viewer.FramesPresented;
            nativeCheckPhase = 6;
            return;
        }
        if (nativeCheckPhase == 6)
        {
            if (viewer.UnityGrassInstanceCount != 0)
                throw new InvalidDataException("Native grass remained enabled after toggling it off.");
            renderer.rendergrass = true;
            Debug.Log("UNITY_NATIVE_GRASS_TOGGLE");
            renderer.SetTimeOfDay(19.5f);
            firstCount = viewer.FramesPresented;
            firstFrameTime = EditorApplication.timeSinceStartup;
            nativeCheckPhase = 7;
            return;
        }
        var dusk = Capture(Camera.main, "Native-Countryside-Dusk");
        int changed = 0;
        for (int i = 0; i < dusk.Length; i += 16)
        {
            var day = countrysideDay[i];
            var pixel = dusk[i];
            if (Math.Abs(day.r - pixel.r) + Math.Abs(day.g - pixel.g) + Math.Abs(day.b - pixel.b) > 30)
                changed++;
        }
        if (changed < 3000) throw new InvalidDataException("Time of day did not visibly alter the native map.");
        Debug.Log($"UNITY_NATIVE_TIME_CAPTURE {changed} changed samples, legacy graphics {viewer.LegacyGraphicsActive}");
        renderer.SetTimeOfDay(12);
        viewer.transform.SetPositionAndRotation(new Vector3(-350, 180, -1180), Quaternion.Euler(10, 0, 0));
        firstCount = viewer.FramesPresented;
        firstFrameTime = EditorApplication.timeSinceStartup;
        nativeCheckPhase = 8;
    }

    private static void CheckNativeOverlays(CodeWalkerWorldView viewer)
    {
        if (EditorApplication.timeSinceStartup - firstFrameTime < 5) return;
        var type = typeof(CodeWalkerWorldView);
        if (nativeCheckPhase >= 12)
        {
            CheckNativeNightAndFallback(viewer);
            return;
        }
        if (nativeCheckPhase >= 10)
        {
            if (nativeCheckPhase == 10)
            {
                if (viewer.UnityShadowDrawCount == 0)
                    throw new InvalidDataException("No meshes reached the native directional shadow pass.");
                shadowDraws = viewer.UnityShadowDrawCount;
                shadedWorld = Capture(Camera.main, "Native-Shadow-On");
                type.GetField("unityShadows", ViewerMembers).SetValue(viewer, false);
                firstCount = viewer.FramesPresented;
                nativeCheckPhase = 11;
                return;
            }
            if (viewer.UnityShadowDrawCount != 0)
                throw new InvalidDataException("Native shadow draws remained enabled after turning shadows off.");
            var unshadedWorld = Capture(Camera.main, "Native-Shadow-Off");
            int shadowed = 0;
            for (int i = 0; i < unshadedWorld.Length; i += 16)
            {
                var a = shadedWorld[i];
                var b = unshadedWorld[i];
                if (b.r + b.g + b.b - a.r - a.g - a.b > 22) shadowed++;
            }
            if (shadowed < 100) throw new InvalidDataException("Native directional shadows did not visibly darken the map.");
            Debug.Log($"UNITY_NATIVE_SHADOW_CAPTURE {shadowDraws} caster draws, {shadowed} darkened samples");
            var renderer = (CodeWalker.Rendering.Renderer)type.GetField("rendererWorld", ViewerMembers).GetValue(viewer);
            renderer.SetTimeOfDay(23);
            firstCount = viewer.FramesPresented;
            firstFrameTime = EditorApplication.timeSinceStartup;
            nativeCheckPhase = 12;
            return;
        }
        if (nativeCheckPhase == 8)
        {
            overlayBase = Capture(Camera.main, "Native-Overlay-Off");
            type.GetField("showPaths", ViewerMembers).SetValue(viewer, true);
            type.GetField("showNavMeshes", ViewerMembers).SetValue(viewer, true);
            type.GetField("unityPathsDepthClip", ViewerMembers).SetValue(viewer, false);
            firstCount = viewer.FramesPresented;
            firstFrameTime = EditorApplication.timeSinceStartup;
            nativeCheckPhase = 9;
            return;
        }
        if (viewer.UnityOverlayDrawCount == 0) throw new InvalidDataException("No native traffic or nav overlay drew.");
        var overlays = Capture(Camera.main, "Native-Overlay-On");
        int changed = 0;
        for (int i = 0; i < overlays.Length; i += 16)
        {
            var a = overlayBase[i];
            var b = overlays[i];
            if (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 30) changed++;
        }
        if (changed < 100) throw new InvalidDataException("Native world overlays did not visibly change the map.");
        Debug.Log($"UNITY_NATIVE_OVERLAY_CAPTURE {viewer.UnityOverlayDrawCount} draws, {changed} changed samples");
        type.GetField("showPaths", ViewerMembers).SetValue(viewer, false);
        type.GetField("showNavMeshes", ViewerMembers).SetValue(viewer, false);
        firstCount = viewer.FramesPresented;
        firstFrameTime = EditorApplication.timeSinceStartup;
        nativeCheckPhase = 10;
    }

    private static void CheckNativeNightAndFallback(CodeWalkerWorldView viewer)
    {
        if (nativeCheckPhase >= 15)
        {
            CheckNativeArchiveReload(viewer);
            return;
        }
        var type = typeof(CodeWalkerWorldView);
        var renderer = (CodeWalker.Rendering.Renderer)type.GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        if (nativeCheckPhase == 12)
        {
            if (viewer.UnityNightLightDrawCount == 0)
                throw new InvalidDataException("No distant lights reached the native night view.");
            nightLightDraws = viewer.UnityNightLightDrawCount;
            nightLightsOn = Capture(Camera.main, "Native-Night-On");
            renderer.renderlodlights = false;
            firstCount = viewer.FramesPresented;
            nativeCheckPhase = 13;
            return;
        }
        if (nativeCheckPhase == 13)
        {
            if (viewer.UnityNightLightDrawCount != 0)
                throw new InvalidDataException("Native distant lights remained enabled after turning LOD lights off.");
            var lightsOff = Capture(Camera.main, "Native-Night-Off");
            int changed = 0;
            for (int i = 0; i < lightsOff.Length; i += 16)
                if (nightLightsOn[i].r + nightLightsOn[i].g + nightLightsOn[i].b -
                    lightsOff[i].r - lightsOff[i].g - lightsOff[i].b > 18) changed++;
            if (changed < 30) throw new InvalidDataException("Native night lights did not visibly change the map.");
            Debug.Log($"UNITY_NATIVE_NIGHT_CAPTURE {nightLightDraws} light batches, {changed} lit samples");
            renderer.SetTimeOfDay(12);
            renderer.renderlodlights = true;
            type.GetField("unityWorldRendering", ViewerMembers).SetValue(viewer, false);
            firstCount = viewer.FramesPresented;
            firstFrameTime = EditorApplication.timeSinceStartup;
            nativeCheckPhase = 14;
            return;
        }
        if (!viewer.LegacyGraphicsActive || viewer.GeometryCount < 150 || viewer.LoadedTextures < 30) return;
        Capture(Camera.main, "Native-Fallback");
        Debug.Log($"UNITY_NATIVE_FALLBACK_CAPTURE {viewer.GeometryCount} legacy geometries");
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-codeWalkerVisualOnly") >= 0)
        {
            Stop(0);
            return;
        }
        type.GetField("unityWorldRendering", ViewerMembers).SetValue(viewer, true);
        var cache = GetCache(viewer);
        originalMods = cache.EnableMods;
        originalDlc = cache.EnableDlc;
        originalDlcLevel = cache.SelectedDlc;
        QueueReload(viewer, originalMods, !originalDlc);
        firstCount = viewer.FramesPresented;
        nativeCheckPhase = 15;
    }

    private static void CheckNativeArchiveReload(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented <= reloadFrame + 5 || viewer.VisibleMapCount == 0 || viewer.UnityTexturedDrawCount < 50) return;
        var cache = GetCache(viewer);
        if (nativeCheckPhase == 15)
        {
            if (cache.EnableDlc == originalDlc) throw new InvalidDataException("Native DLC reload did not change the archive flag.");
            Debug.Log($"UNITY_NATIVE_DLC_RELOAD {cache.EnableDlc}, {viewer.VisibleMapCount} visible maps");
            QueueReload(viewer, !originalMods, originalDlc);
            nativeCheckPhase = 16;
            return;
        }
        if (nativeCheckPhase == 16)
        {
            if (cache.EnableMods == originalMods || cache.EnableDlc != originalDlc)
                throw new InvalidDataException("Native Mods reload did not apply the archive flags.");
            Debug.Log($"UNITY_NATIVE_MODS_RELOAD {cache.EnableMods}, {viewer.VisibleMapCount} visible maps");
            QueueReload(viewer, originalMods, originalDlc);
            nativeCheckPhase = 17;
            return;
        }
        if (cache.EnableMods != originalMods || cache.EnableDlc != originalDlc)
            throw new InvalidDataException("Native reload did not restore the initial archive flags.");
        Debug.Log("UNITY_NATIVE_ARCHIVE_RESTORED");
        Stop(0);
    }

    private static void SetViewMode(CodeWalkerWorldView viewer, string name)
    {
        var method = typeof(CodeWalkerWorldView).GetMethod("SetViewMode", ViewerMembers);
        method.Invoke(viewer, new[] { Enum.Parse(method.GetParameters()[0].ParameterType, name) });
    }

    private static void CheckViewModes(CodeWalkerWorldView viewer)
    {
        if (menuPhase == 6)
        {
            CheckSelectionAndMarkers(viewer);
            return;
        }
        if (menuPhase >= 3)
        {
            CheckArchiveReload(viewer);
            return;
        }

        if (menuPhase == 1)
        {
            if (viewer.VisibleMapCount == 0 || viewer.GeometryCount == 0) return;
            Capture(Camera.main, "Ymaps");
            Debug.Log($"MENU_VIEW_YMAPS {viewer.VisibleMapCount} YMAPs, {viewer.GeometryCount} geometries");
            SetViewMode(viewer, "Model");
            viewer.transform.SetPositionAndRotation(new Vector3(0, 6, -15),
                Quaternion.LookRotation(new Vector3(0, -6, 15)));
            typeof(CodeWalkerWorldView).GetField("modelName", ViewerMembers).SetValue(viewer, "adder");
            menuPhase = 2;
            return;
        }

        if (viewer.VisibleMapCount != 0 || viewer.GeometryCount == 0) return;
        Capture(Camera.main, "Model");
        Debug.Log($"MENU_VIEW_MODEL {viewer.GeometryCount} geometries");
        SetViewMode(viewer, "World");
        if (viewer.transform.position != worldPosition)
            throw new InvalidDataException("Leaving Model did not restore the world position.");
        viewer.transform.rotation = worldRotation;
        var cache = GetCache(viewer);
        originalMods = cache.EnableMods;
        originalDlc = cache.EnableDlc;
        originalDlcLevel = cache.SelectedDlc;
        QueueReload(viewer, originalMods, !originalDlc);
        menuPhase = 3;
    }

    private static CodeWalker.GameFiles.GameFileCache GetCache(CodeWalkerWorldView viewer) =>
        ((GtaWorldSource)typeof(CodeWalkerWorldView).GetField("source", ViewerMembers).GetValue(viewer)).Cache;

    private static void QueueReload(CodeWalkerWorldView viewer, bool mods, bool dlc)
    {
        reloadFrame = viewer.FramesPresented;
        typeof(CodeWalkerWorldView).GetMethod("QueueWorldReload", ViewerMembers)
            .Invoke(viewer, new object[] { mods, dlc, originalDlcLevel });
    }

    private static void CheckArchiveReload(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented <= reloadFrame + 5 || viewer.VisibleMapCount == 0 ||
            viewer.GeometryCount < 150) return;
        var cache = GetCache(viewer);
        if (menuPhase == 3)
        {
            if (cache.EnableDlc == originalDlc) throw new InvalidDataException("DLC flag did not change.");
            Debug.Log($"MENU_RELOAD_DLC {cache.EnableDlc}, {viewer.VisibleMapCount} YMAPs");
            QueueReload(viewer, !originalMods, originalDlc);
            menuPhase = 4;
        }
        else if (menuPhase == 4)
        {
            if (cache.EnableMods == originalMods || cache.EnableDlc != originalDlc)
                throw new InvalidDataException("Mods or DLC flag did not match the reload request.");
            Debug.Log($"MENU_RELOAD_MODS {cache.EnableMods}, {viewer.VisibleMapCount} YMAPs");
            QueueReload(viewer, originalMods, originalDlc);
            menuPhase = 5;
        }
        else
        {
            if (cache.EnableMods != originalMods || cache.EnableDlc != originalDlc)
                throw new InvalidDataException("Archive reload did not restore the initial flags.");
            Debug.Log("MENU_RELOAD_RESTORED");
            menuPhase = 6;
        }
    }

    private static void CheckSelectionAndMarkers(CodeWalkerWorldView viewer)
    {
        var type = typeof(CodeWalkerWorldView);
        if (viewer.FramesPresented <= reloadFrame || (bool)type.GetField("selectRequested", ViewerMembers).GetValue(viewer))
            return;
        if (type.GetField("selectedEntity", ViewerMembers).GetValue(viewer) is CodeWalker.GameFiles.YmapEntityDef entity)
        {
            var markers = (System.Collections.IList)type.GetField("worldMarkers", ViewerMembers).GetValue(viewer);
            type.GetMethod("LoadDefaultMarkers", ViewerMembers).Invoke(viewer, null);
            if (markers.Count != 26) throw new InvalidDataException("The original default marker list was not loaded.");
            type.GetMethod("AddSelectionMarker", ViewerMembers).Invoke(viewer, null);
            if (markers.Count != 27) throw new InvalidDataException("The selected entity was not added as a marker.");
            Capture(Camera.main, "Selection");
            type.GetMethod("ClearWorldMarkers", ViewerMembers).Invoke(viewer, null);
            if (markers.Count != 0) throw new InvalidDataException("Clear markers did not empty the list.");
            Debug.Log($"MENU_SELECTION_MARKERS {entity.Name}, 26 default markers, add selection and clear");
            Stop(0);
            return;
        }

        if (selectionAttempt >= 15) throw new InvalidDataException("No rendered entity was picked in the downtown view.");
        var point = new Vector2((selectionAttempt % 5 - 2) * 0.28f, -0.12f - selectionAttempt / 5 * 0.26f);
        var renderer = (CodeWalker.Rendering.Renderer)type.GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        int onscreen = 0;
        foreach (var rendered in renderer.RenderedDrawables)
        {
            var candidate = rendered.Entity;
            if (candidate?.Archetype == null) continue;
            var center = (candidate.Archetype.BBMin + candidate.Archetype.BBMax) * 0.5f;
            var offset = candidate.Position + SharpDX.Vector3.Transform(center * candidate.Scale, candidate.Orientation)
                - renderer.camera.Position;
            var clip = SharpDX.Vector4.Transform(new SharpDX.Vector4(offset, 1), renderer.camera.ViewProjMatrix);
            if (clip.W <= 0 || clip.Z < 0 || clip.Z > clip.W ||
                Mathf.Abs(clip.X) > clip.W * 0.9f || Mathf.Abs(clip.Y) > clip.W * 0.9f) continue;
            if (++onscreen != selectionAttempt) continue;
            point = new Vector2(clip.X / clip.W, clip.Y / clip.W);
            break;
        }
        selectionAttempt++;
        reloadFrame = viewer.FramesPresented;
        type.GetField("selectionPoint", ViewerMembers).SetValue(viewer, point);
        type.GetField("selectRequested", ViewerMembers).SetValue(viewer, true);
    }

    private static Color32[] Capture(Camera camera, string name, string directory = "Builds/Verification",
        int width = 960, int height = 540)
    {
        var previousActive = RenderTexture.active;
        var previousTarget = camera.targetTexture;
        int samples = camera.allowMSAA ? 4 : 1;
        var target = RenderTexture.GetTemporary(width, height, 24,
            camera.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.Default, samples);
        var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render(); // Includes the map camera's normal OnRenderImage presentation pass.
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            pixels.Apply();
            var colors = pixels.GetPixels32();
            int darkest = 765, brightest = 0;
            for (int i = 0; i < colors.Length; i += 113)
            {
                int value = colors[i].r + colors[i].g + colors[i].b;
                darkest = Math.Min(darkest, value);
                brightest = Math.Max(brightest, value);
            }
            if (brightest - darkest < 60) throw new InvalidDataException("Blank or low-contrast map camera output.");
            var dir = Directory.CreateDirectory(directory);
            string path = Path.Combine(dir.FullName, "CodeWalker-Unity-" + name + ".png");
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            return colors;
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(pixels);
        }
    }

    private static void Stop(int result)
    {
        SessionState.SetInt(Result, result);
        SessionState.SetBool(Stopping, true);
        if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
    }
}
