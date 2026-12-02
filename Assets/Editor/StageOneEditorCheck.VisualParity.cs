using System;
using System.Collections.Generic;
using System.IO;
using CodeWalker.GameFiles;
using UnityEditor;
using UnityEngine;

public static partial class StageOneEditorCheck
{
    private const string VisualParity = "GTA5Unity.EditorCheck.VisualParity";
    private const string PierCheck = "GTA5Unity.EditorCheck.Pier";
    private const string PanCheck = "GTA5Unity.EditorCheck.Pan";
    private const string ParityFolder = "Builds/Verification/VisualParity";
    private const int CaptureDelaySeconds = 14;

    private readonly struct ParityView
    {
        public readonly string Name;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly float TimeOfDay;

        public ParityView(string name, Vector3 position, Quaternion rotation, float timeOfDay = 12)
        {
            Name = name;
            Position = position;
            Rotation = rotation;
            TimeOfDay = timeOfDay;
        }
    }

    private static readonly ParityView[] ParityViews =
    {
        new("Downtown", new Vector3(-350, 180, -1180), Quaternion.Euler(10, 0, 0)),
        new("SecondView", new Vector3(-220, 145, -1085), Quaternion.Euler(10, 42, 0)),
        new("Coast", new Vector3(-1880, 160, -1590), Quaternion.LookRotation(new Vector3(1, -0.38f, 0.14f))),
        new("Countryside", new Vector3(440, 195, 710), Quaternion.LookRotation(new Vector3(0.2f, -0.32f, 1))),
        new("Night", new Vector3(-350, 180, -1180), Quaternion.Euler(10, 0, 0), 23)
    };
    private static int parityViewIndex;
    private static double parityStarted;
    private static int parityInitialFrames;
    private static Color32[] pierFirstFrame;
    private static int pierDayPhase;
    private static readonly List<double> panFrameIntervals = new();
    private static double panStart, lastPanFrame;
    private static int panFrame;

    public static void StartNativeParity() => Start(true, parity: true);
    public static void StartLegacyParity() => Start(false, parity: true);

    private static void CheckPan(CodeWalkerWorldView viewer, bool native)
    {
        if (viewer.FramesPresented == 0) return;
        double now = EditorApplication.timeSinceStartup;
        if (panStart == 0)
        {
            Camera.main.aspect = 16f / 9f;
            Camera.main.transform.SetPositionAndRotation(ParityViews[0].Position, ParityViews[0].Rotation);
            panStart = now + 12;
        }
        double elapsed = now - panStart;
        if (elapsed < 0) return;
        Camera.main.transform.rotation = Quaternion.Euler(10, (float)elapsed * 60, 0);
        if (viewer.FramesPresented != panFrame)
        {
            if (lastPanFrame > 0) panFrameIntervals.Add((now - lastPanFrame) * 1000);
            lastPanFrame = now;
            panFrame = viewer.FramesPresented;
        }
        if (elapsed < 8) return;
        if (panFrameIntervals.Count < 10) throw new InvalidDataException("Too few rendered frames during the pan.");
        panFrameIntervals.Sort();
        string backend = native ? "Native" : "Legacy";
        Debug.Log($"PAN_CAPTURE {backend}: {panFrameIntervals.Count} samples, " +
            $"median {panFrameIntervals[panFrameIntervals.Count / 2]:F1} ms, " +
            $"p95 {panFrameIntervals[panFrameIntervals.Count * 95 / 100]:F1} ms");
        Stop(0);
    }

    private static void CheckPier(CodeWalkerWorldView viewer, bool native)
    {
        if (viewer.FramesPresented == 0) return;
        var camera = Camera.main;
        string backend = native ? "Native" : "Legacy";
        var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
            .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        if (parityStarted == 0)
        {
            camera.aspect = 16f / 9f;
            var position = new Vector3(-1683, 46, -1190);
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(new Vector3(-1658, 28, -1126) - position));
            renderer.SetTimeOfDay(23);
            renderer.timerunning = false;
            renderer.FixedAnimationTime = 1;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        if (EditorApplication.timeSinceStartup - parityStarted < (pierFirstFrame == null ? 15 : 2)) return;
        if (pierDayPhase != 0)
        {
            Capture(camera, backend + (pierDayPhase == 1 ? "-Pier-Day-1" : "-Pier-Day-337"));
            if (pierDayPhase == 2)
            {
                Stop(0);
                return;
            }
            pierDayPhase++;
            renderer.FixedAnimationTime = 3.37;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        if (pierFirstFrame == null)
        {
            pierFirstFrame = Capture(camera, backend + "-Pier-1");
            if (native) Debug.Log($"PIER_SKIN {viewer.UnitySkinnedSurfaceDrawCount} skinned surfaces");
            var maps = (Dictionary<MetaHash, YmapFile>)typeof(CodeWalkerWorldView)
                .GetField("visibleMaps", ViewerMembers).GetValue(viewer);
            var cache = GetCache(viewer);
            var seen = new HashSet<MetaHash>();
            foreach (var map in maps.Values)
            {
                if (map.AllEntities == null) continue;
                foreach (var entity in map.AllEntities)
                {
                    var arch = entity.Archetype;
                    if (arch == null || (entity.Position - new SharpDX.Vector3(-1658, -1126, 25)).LengthSquared() > 1600 ||
                        !seen.Add(arch.Hash)) continue;
                    if (arch.ClipDict.Hash == 0) continue;
                    var drawable = cache.TryGetDrawable(arch);
                    var clips = cache.GetYcd(arch.ClipDict.Hash);
                    var entry = cache.GetYcdEntry(arch.ClipDict.Hash);
                    Debug.Log($"PIER_ASSET {arch.Name} {entity.Position}, drawable={drawable?.GetType().Name}, " +
                        $"bones={drawable?.Skeleton?.Bones?.Items?.Length}, clip={arch.ClipDict}, " +
                        $"root={clips?.ClipMap?.ContainsKey(arch.Hash)}, entry={entry?.Path}, " +
                        $"loaded={clips?.Loaded}, queued={clips?.LoadQueued}, count={clips?.ClipMap?.Count}, error={clips?.LoadException}");
                    if (arch.Name == "p_ferris_wheel_amo_p" && drawable != null &&
                        clips?.ClipMap != null && clips.ClipMap.TryGetValue(arch.Hash, out var wheelClip))
                    {
                        var pose = new CodeWalker.Rendering.Renderable();
                        pose.Init(drawable);
                        pose.Skeleton = pose.Skeleton.Clone();
                        pose.ClipMapEntry = wheelClip;
                        pose.UpdateAnims(1);
                        var bones = pose.Skeleton.Bones.Items;
                        var initial = Array.ConvertAll(bones, bone => bone.AnimTransform);
                        pose.UpdateAnims(3.37);
                        int moved = 0;
                        foreach (var model in pose.HDModels)
                        {
                            int bone = model.BoneIndex;
                            if (bone < bones.Length && initial[bone] != bones[bone].AnimTransform) moved++;
                        }
                        Debug.Log($"PIER_SOURCE_POSE {moved}/{pose.HDModels.Length} bound models change at the sampled frames");
                    }
                    if (arch.Name == "p_ferris_wheel_amo_p" && entry != null && clips?.Loaded != true)
                    {
                        try
                        {
                            var file = new YcdFile(entry);
                            bool decoded = cache.LoadFile(file);
                            Debug.Log($"PIER_DIRECT_CLIP decoded={decoded}, count={file.ClipMap?.Count}, " +
                                $"matching={file.ClipMap?.ContainsKey(arch.Hash)}, error={file.LoadException}");
                        }
                        catch (Exception error)
                        {
                            Debug.Log($"PIER_DIRECT_CLIP {error}");
                        }
                    }
                }
            }
            renderer.FixedAnimationTime = 3.37;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        var next = Capture(camera, backend + "-Pier-337");
        int changed = 0;
        for (int y = 115; y < 410; y++)
        for (int x = 280; x < 680; x++)
        {
            var a = pierFirstFrame[y * 960 + x];
            var b = next[y * 960 + x];
            if (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 30) changed++;
        }
        Debug.Log($"PIER_ANIMATION_CAPTURE {backend}: {changed} changed central pixels");
        if (changed < 100) throw new InvalidDataException("The pier did not visibly animate at the fixed camera pose.");
        renderer.SetTimeOfDay(12);
        renderer.renderclouds = false;
        renderer.FixedAnimationTime = 1;
        pierDayPhase = 1;
        parityStarted = EditorApplication.timeSinceStartup;
    }

    private static void CheckVisualParity(CodeWalkerWorldView viewer, bool native)
    {
        if (native && viewer.LegacyGraphicsActive)
            throw new InvalidDataException("Native baseline accidentally started legacy graphics.");
        if (viewer.FramesPresented == 0) return;

        var camera = Camera.main;
        camera.aspect = 16f / 9f;
        var view = ParityViews[parityViewIndex];
        if (parityStarted == 0)
        {
            var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
                .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
            renderer.timerunning = false;
            renderer.FixedAnimationTime = 14.0;
            renderer.SetWeatherType("EXTRASUNNY");
            renderer.SetTimeOfDay(view.TimeOfDay);
            camera.transform.SetPositionAndRotation(view.Position, view.Rotation);
            parityInitialFrames = viewer.FramesPresented;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        if (EditorApplication.timeSinceStartup - parityStarted < CaptureDelaySeconds ||
            viewer.FramesPresented < parityInitialFrames + 10) return;
        int draws = native ? viewer.UnityWorldDrawCount : viewer.GeometryCount;
        if (viewer.VisibleMapCount == 0 || draws < 50) return;

        string backend = native ? "Native" : "Legacy";
        Capture(camera, backend + "-" + view.Name, ParityFolder);
        Debug.Log($"VISUAL_PARITY_CAPTURE {backend} {view.Name} {viewer.VisibleMapCount} YMAPs {draws} draws" +
            (native ? $", {viewer.UnityWaterSurfaceDrawCount} local water surfaces, {viewer.UnityGrassInstanceCount} grass instances" : ""));
        parityStarted = 0;
        if (++parityViewIndex == ParityViews.Length)
        {
            Debug.Log($"VISUAL_PARITY_COMPLETE {backend}");
            Stop(0);
        }
    }
}
