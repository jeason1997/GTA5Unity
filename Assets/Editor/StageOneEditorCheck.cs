using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class StageOneEditorCheck
{
    private const string Active = "GTA5Unity.EditorCheck.Active";
    private const string Stopping = "GTA5Unity.EditorCheck.Stopping";
    private const string Result = "GTA5Unity.EditorCheck.Result";
    private const string Deadline = "GTA5Unity.EditorCheck.Deadline";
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

    static StageOneEditorCheck()
    {
        if (Application.isBatchMode) EditorApplication.update += Tick;
    }

    public static void Start()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run Tools/VerifyStage1.ps1 to start a background verification session.");
        EditorSceneManager.OpenScene("Assets/Scenes/CodeWalkerMap.unity");
        SessionState.SetBool(Active, true);
        SessionState.SetBool(Stopping, false);
        SessionState.SetFloat(Deadline, (float)EditorApplication.timeSinceStartup + 240);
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
            if (menuPhase != 0)
            {
                CheckViewModes(viewer);
                return;
            }
            if (viewer.VisibleMapCount < 1 || viewer.GeometryCount < 150 || viewer.LoadedTextures < 30) return;
            if (firstFrameTime == 0)
            {
                firstFrameTime = EditorApplication.timeSinceStartup;
                firstCount = viewer.FramesPresented;
            }
            if (EditorApplication.timeSinceStartup - firstFrameTime < 12 || viewer.FramesPresented <= firstCount + 5) return;
            string name = firstView == null ? "Downtown" : "SecondView";
            var pixels = Capture(Camera.main, name);
            Debug.Log($"CodeWalker {name}: {viewer.VisibleMapCount} YMAPs, {viewer.GeometryCount} geometries, {viewer.LoadedTextures} textures, {viewer.FramesPresented} frames.");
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
            if (difference / (pixels.Length / 16 * 3) < 10)
                throw new InvalidDataException("Changing the scene camera did not change the rendered world.");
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

    private static Color32[] Capture(Camera camera, string name)
    {
        const int width = 960, height = 540;
        var previousActive = RenderTexture.active;
        var previousTarget = camera.targetTexture;
        var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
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
            var dir = Directory.CreateDirectory("Builds/Verification");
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
