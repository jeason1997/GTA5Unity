using System.Collections.Generic;
using CodeWalker;
using CodeWalker.GameFiles;
using UnityEngine;
using DxVector = SharpDX.Vector3;

public sealed partial class CodeWalkerWorldView
{
    private enum ViewMode { World, Ymaps, Model }
    private static readonly string[] ViewModes = { "World view", "Ymap view", "Model view" };
    private static readonly string[] ModelNames = {
        "dt1_lod_slod3",
        "dt1_tc_dufo_core",
        "dt1_tc_ufocore",
        "ex_office_citymodel_01",
        "id1_30_build3_dtl2",
        "imp_prop_ship_01a",
        "prop_alien_egg_01",
        "prop_fruit_stand_02",
        "prop_fruit_stand_03",
        "dune",
        "dune2",
        "dune2_hi",
        "adder",
        "adder_hi",
        "kuruma2",
        "kuruma2_hi",
        "infernus",
        "infernus_hi",
        "buzzard",
        "buzzard_hi",
        "rhino",
        "rhino_hi",
        "lazer",
        "lazer_hi",
        "duster",
        "duster_hi",
        "marquis",
        "marquis_hi",
        "submersible",
        "submersible_hi",
        "cargobob",
        "cargobob_hi",
        "sanchez",
        "sanchez_hi"
    };
    private ViewMode viewMode;
    private Vector3 worldViewPosition;
    private string ymapNames = @"dt1_lod
hw1_lod
cs1_lod
cs1_lod2
cs1_lod3
cs2_lod
cs2_lod2
cs3_lod
cs4_lod
cs5_lod
cs6_lod
ch1_lod
ch2_lod
ch2_lod2
ch2_lod3
ch2_lod4
ch3_lod
ss1_lod
sc1_lod
sp1_lod
sm_lod
id1_lod
id2_lod
bh1_lod
vb_lod
po1_lod
ap1_lod
kt1_lod
ufo_lod
ufo_eye
ufo
";
    private string modelName = "dt1_tc_dufo_core";
    private bool mouseSelect;
    private bool showSelectionBounds = true;
    private bool showPaths, showNavMeshes;
    private int collisionRange = 6;
    private readonly bool[] collisionLayers = { true, true, true };
    private readonly List<YndFile> visiblePaths = new();
    private readonly List<YnvFile> visibleNavMeshes = new();
    private readonly List<BoundsStoreItem> visibleCollision = new();
    private bool selectRequested;
    private Vector2 selectionPoint;
    private YmapEntityDef selectedEntity;
    private Archetype modelArchetype;
    private DrawableBase modelDrawable;
    private int selectionTab;
    private static readonly string[] SelectionTabs = { "Entity", "Archetype", "Drawable", "Ext" };
    private const string DefaultMarkerLines = @"-2052, 3237, 1449.036, Zancudo UFO
2490, 3777, 2400, Hippy UFO
2577.396, 3301.573, 52.52076, Sand glyph
-804.8452, 176.4936, 75.40561, bh1_48_michaels
-5.757423, 529.674, 171.1747, ch2_05c_b1
1971.208, 3818.237, 33.46632, cs4_10_trailer003b
760.4618, 7392.803, -126.0774, cs1_09_sea_ufo
501.4398, 5603.96, 795.9738, cs1_10_redeye
51.3909, 5957.7568, 209.614, cs1_10_clue_moon02
400.7087, 5714.5645, 605.0978, cs1_10_clue_rain01
703.442, 6329.8936, 76.4973, cs1_10_clue_rain02
228.7844, 5370.585, 577.2613, cs1_10_clue_moon01
366.4871, 5518.0742, 704.3185, cs1_10_clue_mountain01
41.64376, -779.9391, 832.4024, hw1_22_shipint
-1255.392, 6795.764, -181.9927, cs1_08_sea_base
4285.036, 2967.639, -184.1908, cs5_1_sea_hatch
3041.498, 5584.321, 196.4748, cs2_08_generic02
3406.483, 5498.655, 23.50577, cs2_08_generic01a
1507.081, 6565.075, 8.681923, cs1_09_props_elec_spider1
455.7852, 5586.104, 779.4382, cs1_10_elec_spider_spline052b
3861.661, -4959.252, 91.49448, plg_01_nico_new
-1689.308, 2174.457, 107.2592, ch1_09b_vinesleaf_28
440.8488, 5810.079, 563.4703, Cock face
-3955.667, -4675.212, -1274.563, Interesting...
4512.627, 2623.241, 2500, Interesting...
228.6058, -992.0537, -100, v_garagel";

    private void SetViewMode(ViewMode mode)
    {
        if (mode == viewMode) return;
        if (mode == ViewMode.Model)
        {
            worldViewPosition = transform.position;
            worldViewRotation = transform.rotation;
            framedModel = null;
            transform.position = Vector3.zero;
            if (selectedEntity != null) modelName = selectedEntity.Name;
        }
        else if (viewMode == ViewMode.Model)
        {
            transform.position = worldViewPosition;
            if (unityWorldRendering) transform.rotation = worldViewRotation;
        }
        selectedEntity = null;
        viewMode = mode;
    }

    private Quaternion worldViewRotation;

    private void DrawYmapsTab()
    {
        var world = rendererWorld;
        world.usedynamiclod = GUILayout.Toggle(world.usedynamiclod, "Dynamic LOD");
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && !world.usedynamiclod;
        world.renderchildents = GUILayout.Toggle(world.renderchildents, "Show children");
        GUI.enabled = enabled;
        GUILayout.Label("Ymaps to load:");
        GUI.SetNextControlName("YmapNames");
        ymapNames = GUILayout.TextArea(ymapNames, GUILayout.MinHeight(140));
    }

    private void DrawModelTab()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Model:", GUILayout.Width(48));
        GUI.SetNextControlName("ModelName");
        modelName = GUILayout.TextField(modelName);
        if (GUILayout.Button("▾", GUILayout.Width(30)))
            expandedList = expandedList == "Model" ? null : "Model";
        GUILayout.EndHorizontal();
        if (expandedList != "Model") return;
        foreach (string name in ModelNames)
        {
            if (!GUILayout.Button(name)) continue;
            modelName = name;
            expandedList = null;
            break;
        }
    }

    private void RenderViewMode()
    {
        visibleMaps.Clear();
        if (viewMode == ViewMode.Model)
        {
            RenderModelView();
            selectRequested = false;
            return;
        }

        if (viewMode == ViewMode.World)
        {
            var weather = rendererWorld.weather.CurrentWeatherType;
            source.Space.GetVisibleYmaps(rendererWorld.camera, timeFilter ? (int)rendererWorld.timeofday : -1,
                !weatherFilter || weather == null ? new MetaHash(0) : weather.NameHash, visibleMaps);
            rendererWorld.RenderWorld(visibleMaps, source.Space.TemporaryEntities);
            if (showWater) rendererWorld.RenderWaterQuads(water.GetVisibleQuads(rendererWorld.camera, water.WaterQuads));
            RenderWorldHelpers();
        }
        else
        {
            LoadNamedYmaps();
            foreach (var map in visibleMaps.Values) rendererWorld.RenderYmap(map);
        }
        if (selectRequested)
        {
            selectRequested = false;
            SelectEntityAtPointer();
        }
    }

    private void LoadNamedYmaps()
    {
        foreach (string line in ymapNames.Split('\n'))
        {
            string name = line.Trim();
            if (name.Length == 0) continue;
            uint hash = JenkHash.GenHash(name);
            var map = source.Cache.GetYmap(hash);
            if (map != null && map.Loaded && !visibleMaps.ContainsKey(hash)) visibleMaps.Add(hash, map);
        }
    }

    private void RenderWorldHelpers()
    {
        var world = rendererWorld;
        var camera = world.camera;
        if (showPaths)
        {
            visiblePaths.Clear();
            source.Space.GetVisibleYnds(camera, visiblePaths);
            world.RenderPaths(visiblePaths);
        }
        if (showNavMeshes)
        {
            visibleNavMeshes.Clear();
            source.Space.GetVisibleYnvs(camera, collisionRange, visibleNavMeshes);
            world.RenderNavMeshes(visibleNavMeshes);
        }
        if (!world.rendercollisionmeshes) return;
        visibleCollision.Clear();
        source.Space.GetVisibleBounds(camera, collisionRange, collisionLayers, visibleCollision);
        foreach (var item in visibleCollision)
        {
            var ybn = source.Cache.GetYbn(item.Name);
            if (ybn != null && ybn.Loaded && ybn.Bounds != null) world.RenderCollisionMesh(ybn.Bounds, null);
        }
        foreach (var interior in world.VisibleMlos)
        {
            if (interior.Archetype == null) continue;
            var ybn = source.Cache.GetYbn(interior.Archetype.Hash);
            if (ybn != null && ybn.Loaded && ybn.Bounds != null) world.RenderCollisionMesh(ybn.Bounds, interior);
        }
    }

    private void RenderModelView()
    {
        string name = modelName.Trim();
        if (!uint.TryParse(name, out uint hash)) hash = JenkHash.GenHash(name);
        var cache = source.Cache;
        modelArchetype = cache.GetArchetype(hash);
        modelDrawable = null;
        if (modelArchetype != null)
        {
            rendererWorld.RenderArchetype(modelArchetype, null);
            modelDrawable = cache.TryGetDrawable(modelArchetype);
        }
        else if (cache.GetYmap(hash) is YmapFile map)
            rendererWorld.RenderYmap(map);
        else if (cache.GetYdr(hash) is YdrFile ydr)
        {
            if (ydr.Loaded && ydr.Drawable != null)
            {
                rendererWorld.RenderDrawable(ydr.Drawable, null, null, hash);
                modelDrawable = ydr.Drawable;
            }
        }
        else if (cache.GetYft(hash) is YftFile yft && yft.Loaded && yft.Fragment != null)
        {
            rendererWorld.RenderFragment(null, null, yft.Fragment, hash);
            modelDrawable = yft.Fragment.Drawable;
        }
    }

    private void DrawSelectionTab()
    {
        mouseSelect = GUILayout.Toggle(mouseSelect, "Mouse select (right click)");
        showSelectionBounds = GUILayout.Toggle(showSelectionBounds, "Show selection bounds");
        GUILayout.Label(selectedEntity?.Name ?? (viewMode == ViewMode.Model ? modelArchetype?.Name ?? (modelDrawable != null ? modelName : null) : null) ??
            "Nothing selected");
        selectionTab = GUILayout.Toolbar(selectionTab, SelectionTabs);
        var archetype = viewMode == ViewMode.Model ? modelArchetype : selectedEntity?.Archetype;
        if (selectionTab == 0 && selectedEntity != null)
        {
            var entity = selectedEntity;
            GUILayout.Label($"Ymap: {entity.Ymap?.Name}");
            GUILayout.Label($"Position: {FormattablePosition(entity.Position.X, entity.Position.Y, entity.Position.Z)}");
            GUILayout.Label($"Orientation: {entity.Orientation}");
            GUILayout.Label($"Scale: {entity.Scale}");
            GUILayout.Label($"LOD: {entity._CEntityDef.lodLevel}");
        }
        else if (selectionTab == 1 && archetype != null)
        {
            GUILayout.Label($"Name: {archetype.Name}");
            GUILayout.Label($"Type: {archetype.Type}");
            GUILayout.Label($"Bounds: {archetype.BBMin} to {archetype.BBMax}");
        }
        else if (selectionTab == 2)
        {
            var drawable = viewMode == ViewMode.Model ? modelDrawable :
                archetype == null ? null : source.Cache.TryGetDrawable(archetype);
            if (drawable != null) GUILayout.Label($"Drawable: {drawable.GetType().Name}");
        }
        else if (selectionTab == 3 && selectedEntity?.Extensions != null)
        {
            foreach (var extension in selectedEntity.Extensions) GUILayout.Label(extension.ToString());
        }
    }

    private void DrawSelectionBounds()
    {
        var entity = selectedEntity;
        var archetype = entity?.Archetype;
        if (!showSelectionBounds || archetype == null) return;
        var offset = entity.Position - rendererWorld.camera.Position;
        var min = archetype.BBMin;
        var max = archetype.BBMax;
        var scale = entity.Scale;
        var orientation = entity.Orientation;
        rendererWorld.RenderMouseHit(CodeWalker.Rendering.BoundsShaderMode.Box,
            ref offset, ref min, ref max, ref scale, ref orientation, 0);
        rendererWorld.RenderSelectionGeometry(CodeWalker.MapSelectionMode.Entity);
    }

    private void SelectEntityAtPointer()
    {
        var camera = rendererWorld.camera;
        var direction = camera.MouseRay.Direction;
        var origin = camera.Position + camera.MouseRay.Position;
        float best = float.PositiveInfinity;
        selectedEntity = null;
        foreach (var rendered in rendererWorld.RenderedDrawables)
        {
            var entity = rendered.Entity;
            var archetype = entity?.Archetype;
            if (archetype == null || entity.Scale.X == 0 || entity.Scale.Y == 0 || entity.Scale.Z == 0) continue;
            var rotation = SharpDX.Quaternion.Invert(entity.Orientation);
            var localOrigin = DivideComponents(rotation.Multiply(origin - entity.Position), entity.Scale);
            var localDirection = DivideComponents(rotation.Multiply(direction), entity.Scale);
            float localLength = localDirection.Length();
            if (!float.IsFinite(localLength) || localLength == 0) continue;
            var ray = new SharpDX.Ray(localOrigin, localDirection / localLength);
            var bounds = new SharpDX.BoundingBox(archetype.BBMin, archetype.BBMax);
            if (ray.Intersects(ref bounds, out float distance) && distance / localLength < best)
            {
                best = distance / localLength;
                selectedEntity = entity;
            }
        }
    }

    private static DxVector DivideComponents(DxVector value, DxVector scale) =>
        new(value.X / scale.X, value.Y / scale.Y, value.Z / scale.Z);
}
