using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeWalker.GameFiles;
using UnityEditor;
using UnityEngine;

public static partial class StageOneEditorCheck
{
    private const string VisualParity = "GTA5Unity.EditorCheck.VisualParity";
    private const string PierCheck = "GTA5Unity.EditorCheck.Pier";
    private const string PanCheck = "GTA5Unity.EditorCheck.Pan";
    private const string RendererSwitchCheck = "GTA5Unity.EditorCheck.RendererSwitch";
    private const string DowntownRendererSwitchCheck = "GTA5Unity.EditorCheck.DowntownRendererSwitch";
    private const string WorldRendererSwitchCheck = "GTA5Unity.EditorCheck.WorldRendererSwitch";
    private const string ColdLegacyRendererSwitchCheck = "GTA5Unity.EditorCheck.ColdLegacyRendererSwitch";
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
    private static readonly bool ExtendedRoadSampling = Array.IndexOf(Environment.GetCommandLineArgs(), "-roadExtended") >= 0;
    private static readonly bool CoastRoadSampling = Array.IndexOf(Environment.GetCommandLineArgs(), "-coast0657") >= 0;
    private static readonly Vector3 RoadPosition = new(-307.56f, 177.82f, -1159.84f);
    private static readonly Quaternion RoadRotation = Quaternion.LookRotation(new Vector3(0.20347f, -0.28157f, -0.93772f));
    private static readonly ParityView[] RoadNeighborhoods =
    {
        new("Intersection", new Vector3(-210, 125, -1330), Quaternion.Euler(27, 208, 0), 7.8f),
        new("Overpass", new Vector3(-165, 103, -1370), Quaternion.Euler(23, 154, 0), 7.8f)
    };
    private static Color32[] pierFirstFrame;
    private static int pierDayPhase;
    private static readonly List<double> panFrameIntervals = new();
    private static readonly bool SettledPan = Array.IndexOf(Environment.GetCommandLineArgs(), "-settledShadowPan") >= 0;
    private static double panStart, lastPanFrame;
    private static int panFrame;
    private static long panWorldDraws, panShadowDraws;
    private static int switchPhase;
    private static int switchFrame;
    private static int switchView;
    private static double switchStarted;
    private static HashSet<YmapEntityDef> referenceSwitchEntities;
    private static Color32[] referenceSwitchFrame;
    private static Dictionary<uint, int> referenceSwitchSurfaces;

    public static void StartNativeParity() => Start(true, parity: true);
    public static void StartLegacyParity() => Start(false, parity: true);

    private static void CheckRoadSampling(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented == 0) return;
        var camera = Camera.main;
        var viewerType = typeof(CodeWalkerWorldView);
        var renderer = (CodeWalker.Rendering.Renderer)viewerType.GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        if (parityStarted == 0)
        {
            camera.aspect = 16f / 9f;
            camera.transform.SetPositionAndRotation(
                CoastRoadSampling ? new Vector3(-350, 203, -1144) : RoadPosition,
                CoastRoadSampling ? Quaternion.Euler(25.5f, 205.5f, 0) : RoadRotation);
            renderer.timerunning = false;
            renderer.SetTimeOfDay(CoastRoadSampling ? 6 + 57 / 60f : 7 + 48 / 60f);
            renderer.FixedAnimationTime = 1;
            parityInitialFrames = viewer.FramesPresented;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        bool legacy = viewer.LegacyGraphicsActive;
        int neighborhood = parityViewIndex - 1;
        bool noShadows = !legacy && parityViewIndex == (ExtendedRoadSampling ? RoadNeighborhoods.Length + 1 : 1);
        int wait = noShadows ? 3 : ExtendedRoadSampling || CoastRoadSampling ? 30 : 14;
        if (EditorApplication.timeSinceStartup - parityStarted < wait ||
            (ExtendedRoadSampling && !noShadows && viewer.FramesPresented - parityInitialFrames < 180)) return;
        string backend = legacy ? "Legacy" : "Native";
        string view = noShadows ? "-NoShadows" : parityViewIndex == 0 ? "" : "-" + RoadNeighborhoods[neighborhood].Name;
        string time = CoastRoadSampling ? "-0657" : "-0748";
        Capture(camera, backend + time + view, "Builds/Verification/RoadSampling", 1920, 1080);
        Debug.Log($"ROAD_CAPTURE {backend}{view}: weather {renderer.weather.CurrentWeatherType?.Name}, " +
            $"draws {viewer.UnityWorldDrawCount}, textured {viewer.UnityTexturedDrawCount}, shadows {viewer.UnityShadowDrawCount}, " +
            $"settling frames {viewer.FramesPresented - parityInitialFrames}");
        if (ExtendedRoadSampling && !noShadows && parityViewIndex < RoadNeighborhoods.Length)
        {
            var next = RoadNeighborhoods[parityViewIndex++];
            camera.transform.SetPositionAndRotation(next.Position, next.Rotation);
            parityInitialFrames = viewer.FramesPresented;
            parityStarted = EditorApplication.timeSinceStartup;
            return;
        }
        if (legacy)
        {
            Stop(0);
            return;
        }
        if (noShadows)
        {
            if (CoastRoadSampling)
            {
                Stop(0);
                return;
            }
            var readout = viewerType.GetMethod("FormatLightingReadout", ViewerMembers);
            var dragSun = viewerType.GetMethod("DragSun", ViewerMembers);
            renderer.controllightdir = false;
            renderer.controltimeofday = true;
            renderer.SetTimeOfDay(7 + 18 / 60f);
            dragSun.Invoke(viewer, new object[] { 15f, 0f });
            var timeText = (string)readout.Invoke(viewer, null);
            renderer.controllightdir = true;
            var manualText = (string)readout.Invoke(viewer, null);
            if (!timeText.Contains("07:48") || !manualText.Contains("Manual light") || !manualText.Contains("07:48"))
                throw new InvalidDataException("The time readout did not follow a simulated sun drag.");
            Debug.Log($"ROAD_TIME_READOUT {timeText} | {manualText}");
            Stop(0);
            return;
        }
        if (ExtendedRoadSampling)
        {
            camera.transform.SetPositionAndRotation(RoadPosition, RoadRotation);
            parityInitialFrames = viewer.FramesPresented;
        }
        viewerType.GetField("unityShadows", ViewerMembers).SetValue(viewer, false);
        parityViewIndex++;
        parityStarted = EditorApplication.timeSinceStartup + (ExtendedRoadSampling ? 17 : 0);
    }

    private static void CheckColdLegacyRendererSwitch(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented == 0) return;
        if (switchPhase == 0)
        {
            if (viewer.LegacyGraphicsActive)
                throw new InvalidDataException("The legacy renderer must be cold at the start of this check.");
            Camera.main.aspect = 16f / 9f;
            var view = ParityViews[0];
            Camera.main.transform.SetPositionAndRotation(view.Position, view.Rotation);
            var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
                .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
            renderer.timerunning = false;
            renderer.SetTimeOfDay(view.TimeOfDay);
            switchStarted = EditorApplication.timeSinceStartup;
            switchPhase++;
            return;
        }
        if (switchPhase == 1)
        {
            if (EditorApplication.timeSinceStartup - switchStarted < 14) return;
            referenceSwitchFrame = Capture(Camera.main, "Cold-Native-Before", "Builds/Verification/RendererSwitch");
            typeof(CodeWalkerWorldView).GetField("unityWorldRendering", ViewerMembers).SetValue(viewer, false);
            switchFrame = Time.frameCount;
            switchPhase++;
            return;
        }
        if (switchPhase == 2)
        {
            if (Time.frameCount <= switchFrame || !viewer.LegacyGraphicsActive) return;
            Debug.Log($"RENDERER_SWITCH ColdLegacy first geometry={viewer.GeometryCount}");
            var pixels = Capture(Camera.main, "Cold-Legacy-First", "Builds/Verification/RendererSwitch");
            double difference = SwitchFrameDifference(pixels, referenceSwitchFrame);
            Debug.Log($"RENDERER_SWITCH ColdLegacy first mean RGB difference={difference:F3}");
            if (difference > 3 && viewer.GeometryCount < 100)
                throw new InvalidDataException("Switching exposed an incomplete legacy frame.");
            switchStarted = EditorApplication.timeSinceStartup;
            switchPhase++;
            return;
        }
        if (EditorApplication.timeSinceStartup - switchStarted < 14) return;
        Debug.Log($"RENDERER_SWITCH ColdLegacy settled geometry={viewer.GeometryCount}");
        Capture(Camera.main, "Cold-Legacy-Settled", "Builds/Verification/RendererSwitch");
        Stop(0);
    }

    private static void CheckRendererSwitch(CodeWalkerWorldView viewer)
    {
        if (viewer.FramesPresented == 0) return;
        var backend = typeof(CodeWalkerWorldView).GetField("unityWorldRendering", ViewerMembers);
        var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
            .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
        double now = EditorApplication.timeSinceStartup;
        bool compareWorld = SessionState.GetBool(WorldRendererSwitchCheck, false);
        var view = ParityViews[compareWorld ? switchView : SessionState.GetBool(DowntownRendererSwitchCheck, false) ? 0 : 3];
        if (switchPhase == 0)
        {
            Camera.main.aspect = 16f / 9f;
            referenceSwitchEntities = null;
            Camera.main.transform.SetPositionAndRotation(view.Position, view.Rotation);
            renderer.timerunning = false;
            renderer.SetTimeOfDay(view.TimeOfDay);
            typeof(CodeWalkerWorldView).GetField("captureRenderedEntities", ViewerMembers).SetValue(viewer, true);
            switchPhase++;
            switchStarted = now;
            switchFrame = viewer.FramesPresented;
            return;
        }

        double delay = switchPhase == 2 ? 0 : switchPhase == 4 ? 3 : 14;
        if (now - switchStarted < delay || viewer.FramesPresented <= switchFrame) return;
        var entities = new HashSet<YmapEntityDef>();
        foreach (var draw in renderer.RenderedDrawables)
            if (draw.Entity != null) entities.Add(draw.Entity);
        string label = switchPhase switch
        {
            1 => "Legacy",
            2 => "Native-First",
            3 => "Native-Settled",
            _ => "Legacy-Return"
        };
        int grass = viewer.UnityGrassInstanceCount;
        int treeLods = viewer.UnityTreeLodDrawCount;
        if (!(bool)backend.GetValue(viewer))
        {
            grass = 0;
            foreach (var batch in renderer.shaders.RenderInstBatches) grass += batch.Batch.InstanceCount;
            treeLods = 0;
            foreach (var bucket in renderer.shaders.RenderBuckets)
                foreach (var batch in bucket.TreesLodBatches)
                    treeLods += batch.Geometries.Count;
        }
        int shared = 0;
        if (referenceSwitchEntities != null)
            foreach (var entity in entities)
                if (referenceSwitchEntities.Contains(entity)) shared++;
        Debug.Log($"RENDERER_SWITCH {view.Name} {label} entities={entities.Count} shared={shared} grass={grass} treeLodSurfaces={treeLods}");
        if (switchPhase == 3)
        {
            LogSwitchEntityDifferences("LegacyOnly", referenceSwitchEntities, entities);
            LogSwitchEntityDifferences("NativeOnly", entities, referenceSwitchEntities);
            var nativeSurfaces = (Dictionary<uint, int>)typeof(CodeWalkerWorldView)
                .GetField("capturedUnitySurfaces", ViewerMembers).GetValue(viewer);
            var shaders = new HashSet<uint>(referenceSwitchSurfaces.Keys);
            shaders.UnionWith(nativeSurfaces.Keys);
            foreach (uint shader in shaders)
            {
                referenceSwitchSurfaces.TryGetValue(shader, out int legacyCount);
                nativeSurfaces.TryGetValue(shader, out int nativeCount);
                if (legacyCount != nativeCount)
                    Debug.Log($"RENDERER_SWITCH SurfaceDiff {new MetaHash(shader)} legacy={legacyCount} native={nativeCount}");
            }
        }
        var pixels = Capture(Camera.main, compareWorld ? view.Name + "-" + label : label, "Builds/Verification/RendererSwitch");
        if (switchPhase == 1) referenceSwitchFrame = pixels;
        if (switchPhase == 2)
        {
            double mean = SwitchFrameDifference(pixels, referenceSwitchFrame);
            Debug.Log($"RENDERER_SWITCH First-frame mean RGB difference={mean:F3}");
            if (entities.Count < referenceSwitchEntities.Count / 2 && mean > 3)
                throw new InvalidDataException("Switching exposed an incomplete native frame.");
        }
        if (switchPhase == 4)
        {
            if (viewer.UnityWorldDrawCount != 0 || entities.Count == 0)
                throw new InvalidDataException("Legacy rendering did not resume after switching back.");
            if (compareWorld && ++switchView < 4)
            {
                switchPhase = 0;
                return;
            }
            Stop(0);
            return;
        }
        if (switchPhase == 1)
        {
            referenceSwitchEntities = entities;
            referenceSwitchSurfaces = new Dictionary<uint, int>();
            foreach (var bucket in renderer.shaders.RenderBuckets)
                foreach (var batch in bucket.Batches.Values)
                {
                    uint shader = batch.Key.ShaderFile.Hash;
                    referenceSwitchSurfaces.TryGetValue(shader, out int count);
                    referenceSwitchSurfaces[shader] = count + batch.Geometries.Count;
                }
            backend.SetValue(viewer, true);
        }
        if (switchPhase == 3) backend.SetValue(viewer, false);
        switchPhase++;
        switchStarted = now;
        switchFrame = viewer.FramesPresented;
    }

    private static double SwitchFrameDifference(Color32[] current, Color32[] reference)
    {
        long difference = 0;
        for (int i = 0; i < current.Length; i += 16)
            difference += Math.Abs(current[i].r - reference[i].r) + Math.Abs(current[i].g - reference[i].g) +
                Math.Abs(current[i].b - reference[i].b);
        return difference / ((current.Length / 16) * 3.0);
    }

    private static void LogSwitchEntityDifferences(string label, HashSet<YmapEntityDef> from, HashSet<YmapEntityDef> other)
    {
        int count = 0;
        foreach (var entity in from)
        {
            if (other.Contains(entity)) continue;
            if (++count > 40) continue;
            var position = entity.Position;
            var screen = Camera.main.WorldToViewportPoint(new Vector3(position.X, position.Z, position.Y));
            Debug.Log($"RENDERER_SWITCH {label} {entity.Archetype?.Name} {entity._CEntityDef.lodLevel} screen={screen} world={position}");
        }
        Debug.Log($"RENDERER_SWITCH {label} total={count}");
    }

    private static void CheckPan(CodeWalkerWorldView viewer, bool native)
    {
        if (viewer.FramesPresented == 0) return;
        double now = EditorApplication.timeSinceStartup;
        if (panStart == 0)
        {
            Camera.main.aspect = 16f / 9f;
            Camera.main.transform.SetPositionAndRotation(ParityViews[0].Position, ParityViews[0].Rotation);
            if (SettledPan)
            {
                var renderer = (CodeWalker.Rendering.Renderer)typeof(CodeWalkerWorldView)
                    .GetField("rendererWorld", ViewerMembers).GetValue(viewer);
                renderer.timerunning = false;
                renderer.SetTimeOfDay(7.8f);
                renderer.FixedAnimationTime = 1;
                Debug.Log($"PAN_CONDITIONS 07:48, weather {renderer.weather.CurrentWeatherType?.Name}");
            }
            panStart = now + (SettledPan ? 26 : 12);
        }
        double elapsed = now - panStart;
        if (elapsed < (SettledPan ? -6 : 0)) return;
        Camera.main.transform.rotation = Quaternion.Euler(10, (float)elapsed * 60, 0);
        if (elapsed < 0) return;
        if (viewer.FramesPresented != panFrame)
        {
            if (lastPanFrame > 0)
            {
                panFrameIntervals.Add((now - lastPanFrame) * 1000);
                panWorldDraws += viewer.UnityWorldDrawCount;
                panShadowDraws += viewer.UnityShadowDrawCount;
            }
            lastPanFrame = now;
            panFrame = viewer.FramesPresented;
        }
        if (elapsed < (SettledPan ? 12 : 8)) return;
        if (panFrameIntervals.Count < 10) throw new InvalidDataException("Too few rendered frames during the pan.");
        string backend = native ? "Native" : "Legacy";
        if (SettledPan)
        {
            const string folder = "Builds/Verification/ShadowPan";
            Directory.CreateDirectory(folder);
            using var csv = new StreamWriter(Path.Combine(folder, backend + ".csv"));
            csv.WriteLine("frame_interval_ms");
            foreach (double interval in panFrameIntervals)
                csv.WriteLine(interval.ToString("F3", CultureInfo.InvariantCulture));
            if (native)
                Debug.Log($"PAN_DRAWS mean world {panWorldDraws / panFrameIntervals.Count}, shadow {panShadowDraws / panFrameIntervals.Count}");
        }
        panFrameIntervals.Sort();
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
