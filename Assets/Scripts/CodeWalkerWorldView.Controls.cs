using System;
using System.Globalization;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using UnityEngine;
using DxVector = SharpDX.Vector3;

public sealed partial class CodeWalkerWorldView
{
    private enum Menu { None, View, Markers, Selection, General, Render, Helpers, Lighting, JenkGen }
    private Menu menu;
    private Menu lastMenu = Menu.View;
    private bool menuTextFocused;
    private bool leftDrag, rightDrag, showWater;
    private Vector3 startPosition;
    private Quaternion startRotation;
    private Vector2 menuScroll;
    private GUISkin viewerSkin;
    private float UiScale => Mathf.Clamp(Screen.height / 650f, 1.3f, 2.5f);
    private bool expandedTools, showToolbar;
    private float ToolsWidth => Mathf.Min(expandedTools ? 560 : 348, Screen.width / UiScale - 16);
    private Rect MenuArea => new(Screen.width / UiScale - ToolsWidth - 8, 43, ToolsWidth, Screen.height / UiScale - 72);
    private Rect ToolbarArea => new(Screen.width / UiScale - 340, 5, 290, 30);
    private bool invertMouse;
    private bool timeFilter = true, weatherFilter = true, statusBar = true, errorConsole;
    private string expandedList;
    private string preferredDlcLevel;
    private bool showAbout;
    private string jenkInput = "";
    private int jenkEncoding;
    private int cloudParam;
    private string nearClipText, farClipText;
    private static readonly string[] JenkEncodings = { "UTF8", "ASCII" };
    private static readonly string[] CameraModes = { "Perspective", "Orthographic", "2D Map" };
    private static readonly string[] RenderModes = { "Default", "Single texture", "Vertex normals",
        "Vertex tangents", "Vertex colour 1", "Vertex colour 2", "Vertex colour 3",
        "Texture coord 1", "Texture coord 2", "Texture coord 3" };
    private static readonly string[] TextureCoordinates = { "Texture coord 1", "Texture coord 2", "Texture coord 3" };
    private static readonly ShaderParamNames[] TextureSamplers = RenderableGeometry.GetTextureSamplerList();
    private static readonly string[] TextureSamplerNames = TextureSamplers.Select(sampler => sampler.ToString()).ToArray();
    private static readonly string[] WeatherRegions = { "GLOBAL", "URBAN" };
    private static readonly string[] BoundsStyles = { "None", "Boxes", "Spheres" };
    private static readonly BoundsShaderMode[] BoundsModes = { BoundsShaderMode.None, BoundsShaderMode.Box, BoundsShaderMode.Sphere };
    private static readonly string[] LodLabels = { "ORPHANHD", "HD", "LOD", "SLOD1", "SLOD2", "SLOD3", "SLOD4" };
    private static readonly rage__eLodType[] LodLevels = {
        rage__eLodType.LODTYPES_DEPTH_ORPHANHD, rage__eLodType.LODTYPES_DEPTH_HD,
        rage__eLodType.LODTYPES_DEPTH_LOD, rage__eLodType.LODTYPES_DEPTH_SLOD1,
        rage__eLodType.LODTYPES_DEPTH_SLOD2, rage__eLodType.LODTYPES_DEPTH_SLOD3,
        rage__eLodType.LODTYPES_DEPTH_SLOD4
    };

    private void ResetViewState()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
        showWater = true;
        leftDrag = rightDrag = false;
        menu = Menu.None;
        ResetCamera();
    }

    private void ResetCamera()
    {
        transform.SetPositionAndRotation(startPosition, startRotation);
        var camera = rendererWorld.camera;
        camera.CurrentRotation = camera.TargetRotation = DxVector.Zero;
        camera.TargetDistance = camera.CurrentDistance = 1;
        camera.OrthographicTargetSize = camera.OrthographicSize = 1000;
        ChangeCameraMode("Perspective");
    }

    private void ReadViewerInput()
    {
        if (Application.isBatchMode || !Application.isFocused)
        {
            leftDrag = rightDrag = false;
            return;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) CloseMenu();
        Vector2 mouse = Input.mousePosition;
        var point = new Vector2(mouse.x, Screen.height - mouse.y);
        Vector2 menuPoint = point / UiScale;
        bool overMenu = (menuPoint.y < 42 && menuPoint.x >= Screen.width / UiScale - 44)
            || (menu != Menu.None && MenuArea.Contains(menuPoint))
            || (showToolbar && ToolbarArea.Contains(menuPoint));
        bool inView = new Rect(0, 0, Screen.width, Screen.height).Contains(point) && !overMenu;
        bool mouseDown = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
        if (Input.GetMouseButtonDown(0)) leftDrag = inView;
        if (Input.GetMouseButtonDown(1)) rightDrag = inView;
        if (!Input.GetMouseButton(0)) leftDrag = false;
        if (!Input.GetMouseButton(1)) rightDrag = false;
        if (inView && Input.GetMouseButtonDown(1) && mouseSelect)
        {
            float height = unityWorldRendering ? Screen.height : Mathf.Min(Screen.height, Screen.width * (Height / (float)Width));
            float width = unityWorldRendering ? Screen.width : height * Width / Height;
            selectionPoint = new Vector2((2 * point.x - Screen.width) / width,
                (Screen.height - 2 * point.y) / height);
            selectRequested = Mathf.Abs(selectionPoint.x) <= 1 && Mathf.Abs(selectionPoint.y) <= 1;
        }
        if (menu != Menu.None && menuTextFocused && !mouseDown) return;
        if (Input.GetKeyDown(KeyCode.C) && !overMenu) mouseSelect = !mouseSelect;
        if (Input.GetKeyDown(KeyCode.T) && !overMenu) showToolbar = !showToolbar;
        if (overMenu) return;
        // The legacy mouse axes have sensitivity 0.1. Restore pixel-sized relative counts
        // and invert Unity's upward Y to match WinForms' downward Y before MouseRotate.
        float dx = mouseDown ? 0 : Input.GetAxisRaw("Mouse X") * 10;
        float dy = mouseDown ? 0 : Input.GetAxisRaw("Mouse Y") * (invertMouse ? 10 : -10);
        bool slow = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        float zoom = inView ? Input.mouseScrollDelta.y : 0;
        if (!slow && Input.GetKeyDown(KeyCode.Z)) zoom++;
        if (!slow && Input.GetKeyDown(KeyCode.X)) zoom--;
        MoveCamera(Axis(KeyCode.D, KeyCode.A), Axis(KeyCode.R, KeyCode.F), Axis(KeyCode.W, KeyCode.S),
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
            slow, zoom, leftDrag, rightDrag,
            dx, dy, Time.unscaledDeltaTime);
    }

    private static int Axis(KeyCode positive, KeyCode negative) =>
        (Input.GetKey(positive) ? 1 : 0) - (Input.GetKey(negative) ? 1 : 0);

    private void MoveCamera(int x, int y, int z, bool fast, bool slow, float wheel,
        bool rotate, bool sun, float dx, float dy, float elapsed)
    {
        var camera = rendererWorld.camera;
        if (wheel != 0) camera.MouseZoom(wheel > 0 ? 120 : -120);
        if (rotate && !camera.IsMapView && (dx != 0 || dy != 0)) RotateCamera(dx, dy);
        if (sun) DragSun(dx, dy);
        float step = 50 * Mathf.Min(elapsed, 0.1f);
        if (fast) step *= 5;
        if (slow) step *= 0.2f;
        DxVector move;
        if (camera.IsMapView)
        {
            move = new DxVector(x, y + z, 0) * step * Mathf.Min(camera.OrthographicTargetSize * 0.01f, 50);
            if (rotate) move += new DxVector(-dx, dy, 0) * (camera.OrthographicSize / Mathf.Max(1, Screen.height));
        }
        else move = new DxVector(x, y, -z) * step * Mathf.Min(camera.TargetDistance, 20);
        var offset = SharpDX.Vector3.Transform(move, camera.ViewInvQuaternion);
        transform.position += new Vector3(offset.X, offset.Z, offset.Y);
    }

    private void RotateCamera(float dx, float dy)
    {
        // GTA is Z-up, mapped to Unity's world Y. Derive heading and pitch
        // separately and rebuild the pose with a level horizon.
        Vector3 forward = transform.forward;
        float yaw = Mathf.Atan2(forward.x, forward.z);
        float pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1, 1));
        float sensitivity = rendererWorld.camera.Sensitivity;
        yaw += dx * sensitivity;
        pitch = Mathf.Clamp(pitch - dy * sensitivity, -1.55f, 1.55f);
        var direction = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch),
            Mathf.Cos(yaw) * Mathf.Cos(pitch));
        transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
    }

    private void DragSun(float dx, float dy)
    {
        if (rendererWorld.controllightdir)
        {
            rendererWorld.lightdirx += dx * rendererWorld.camera.Sensitivity;
            rendererWorld.lightdiry += dy * rendererWorld.camera.Sensitivity;
        }
        else if (rendererWorld.controltimeofday)
            rendererWorld.SetTimeOfDay(Mathf.Repeat(rendererWorld.timeofday + (dx - dy) / 30f, 24));
    }

    private void DrawViewerMenu()
    {
        if (!initialized || failure != null) return;
        Matrix4x4 previous = GUI.matrix;
        var originalSkin = GUI.skin;
        if (viewerSkin == null)
        {
            viewerSkin = Instantiate(originalSkin);
            foreach (var style in new[] { viewerSkin.label, viewerSkin.button, viewerSkin.toggle,
                viewerSkin.textField, viewerSkin.textArea })
                style.fontSize = 14;
            viewerSkin.label.wordWrap = true;
        }
        GUI.skin = viewerSkin;
        GUI.matrix = Matrix4x4.Scale(new Vector3(UiScale, UiScale, 1)) * previous;
        try
        {
            DrawMarkersOverlay();
            DrawScaledTools();
        }
        finally
        {
            GUI.matrix = previous;
            GUI.skin = originalSkin;
        }
    }

    private string FormatLightingReadout()
    {
        var world = rendererWorld;
        int minutes = Mathf.FloorToInt(Mathf.Repeat(world.timeofday, 24) * 60);
        string time = $"{minutes / 60:00}:{minutes % 60:00}";
        if (!world.controllightdir) return $"Time of day  {time}";
        float yaw = Mathf.Repeat(world.lightdirx * Mathf.Rad2Deg, 360);
        float pitch = world.lightdiry * Mathf.Rad2Deg;
        return $"Manual light  {yaw:0.0}° / {pitch:0.0}°   Timecycle {time}";
    }

    private void DrawScaledTools()
    {
        var world = rendererWorld;
        float width = Screen.width / UiScale;
        if (GUI.Button(new Rect(width - 42, 5, 34, 30), menu == Menu.None ? "<<" : ">>"))
        {
            if (menu == Menu.None) menu = lastMenu;
            else CloseMenu();
        }
        if (showToolbar) DrawToolbar();
        int minutes = (int)(world.timeofday * 60);
        if (statusBar)
        {
            string renderStatus = unityWorldRendering
                ? $"Unity | {VisibleMapCount} YMAPs | {UnityWorldDrawCount} mesh draws | {UnityWaterDrawCount} water quads"
                : world.GetStatusText();
            GUI.Label(new Rect(10, Screen.height / UiScale - 24, width - 20, 24),
                $"{FormatLightingReadout()} | {renderStatus}");
        }
        if (menu == Menu.None) return;
        var previousColor = GUI.color;
        GUI.color = new Color(0.075f, 0.10f, 0.13f, 0.96f);
        GUI.DrawTexture(MenuArea, Texture2D.whiteTexture);
        GUI.color = previousColor;
        GUILayout.BeginArea(MenuArea, GUI.skin.box);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Tools...", GUILayout.Height(27)))
            expandedList = expandedList == "Tools" ? null : "Tools";
        if (GUILayout.Button("About...", GUILayout.Height(27))) showAbout = !showAbout;
        if (GUILayout.Button(expandedTools ? ">>" : "<<", GUILayout.Width(37), GUILayout.Height(27)))
            expandedTools = !expandedTools;
        GUILayout.EndHorizontal();
        if (expandedList == "Tools")
        {
            if (GUILayout.Button("Selection info...")) OpenMenu(Menu.Selection);
            if (GUILayout.Button("JenkGen...")) OpenMenu(Menu.JenkGen);
            if (GUILayout.Button("Options...")) OpenMenu(Menu.General);
        }
        if (showAbout)
            GUILayout.Label("CodeWalker by dexyfex\nSources and notices: StreamingAssets/CodeWalker");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("View", GUILayout.Height(27))) OpenMenu(Menu.View);
        if (GUILayout.Button("Markers", GUILayout.Height(27))) OpenMenu(Menu.Markers);
        if (GUILayout.Button("Selection", GUILayout.Height(27))) OpenMenu(Menu.Selection);
        if (GUILayout.Button("Options", GUILayout.Height(27))) OpenMenu(Menu.General);
        GUILayout.EndHorizontal();
        if (menu == Menu.View)
        {
            DrawList("Mode", ViewModes, (int)viewMode, index => SetViewMode((ViewMode)index));
            int tab = GUILayout.Toolbar((int)viewMode, new[] { "World", "Ymaps", "Model" });
            SetViewMode((ViewMode)tab);
        }
        else if (menu is Menu.General or Menu.Render or Menu.Helpers or Menu.Lighting)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("General", GUILayout.Height(26))) menu = Menu.General;
            if (GUILayout.Button("Render", GUILayout.Height(26))) menu = Menu.Render;
            if (GUILayout.Button("Helpers", GUILayout.Height(26))) menu = Menu.Helpers;
            if (GUILayout.Button("Lighting", GUILayout.Height(26))) menu = Menu.Lighting;
            GUILayout.EndHorizontal();
        }
        menuScroll = GUILayout.BeginScrollView(menuScroll);
        if (menu == Menu.Markers) DrawMarkersTab();
        else if (menu == Menu.Selection) DrawSelectionTab();
        else if (menu == Menu.JenkGen) DrawJenkGen();
        else if (menu == Menu.View && viewMode == ViewMode.Ymaps) DrawYmapsTab();
        else if (menu == Menu.View && viewMode == ViewMode.Model) DrawModelTab();
        else if (menu == Menu.General)
        {
            var camera = world.camera;
            DrawList("Camera mode", CameraModes, camera.IsMapView ? 2 : camera.IsOrthographic ? 1 : 0,
                index => ChangeCameraMode(CameraModes[index]));
            float fov = DrawSlider("Field of view", camera.FieldOfView, 0.1f, 2, 100);
            if (fov != camera.FieldOfView)
            {
                camera.FieldOfView = fov;
                camera.UpdateProj = true;
            }
            world.MapViewDetail = DrawSlider("Map view detail", world.MapViewDetail, 0.2f, 3, 10);
            if (GUILayout.Button("Reset camera")) ResetCamera();
            invertMouse = GUILayout.Toggle(invertMouse, "Invert mouse");
            world.renderentities = GUILayout.Toggle(world.renderentities, "Show entities");
            world.rendercars = GUILayout.Toggle(world.rendercars, "Show car generators");
            world.rendertimedents = GUILayout.Toggle(world.rendertimedents, "Show timed entities");
            world.rendertimedentsalways = GUILayout.Toggle(world.rendertimedentsalways, "always");
            showWater = GUILayout.Toggle(showWater, "Show water quads");
            world.rendergrass = GUILayout.Toggle(world.rendergrass, "Show grass");
            world.renderinteriors = GUILayout.Toggle(world.renderinteriors, "Show interiors");
            world.rendercollisionmeshes = GUILayout.Toggle(world.rendercollisionmeshes, "Show collision meshes");
            collisionRange = (int)DrawSlider("Collision/nav mesh range", collisionRange, 1, 15, 1);
            GUILayout.Label("Collision mesh layers:");
            GUILayout.BeginHorizontal();
            for (int layer = 0; layer < collisionLayers.Length; layer++)
                collisionLayers[layer] = GUILayout.Toggle(collisionLayers[layer], layer.ToString());
            world.rendercollisionmeshlayerdrawable = GUILayout.Toggle(world.rendercollisionmeshlayerdrawable, "Drawable");
            GUILayout.EndHorizontal();
        }
        else if (menu == Menu.View)
        {
            int lod = System.Array.IndexOf(LodLevels, world.renderworldMaxLOD);
            DrawList("Max LOD", LodLabels, Mathf.Max(0, lod), index => world.renderworldMaxLOD = LodLevels[index]);
            GUILayout.Space(24);
            GUILayout.Label($"Detail distance  {world.renderworldDetailDistMult:0.0}");
            int detail = Mathf.RoundToInt(world.renderworldDetailDistMult * 10);
            detail = Mathf.RoundToInt(GUILayout.HorizontalSlider(detail, 0, 50));
            world.renderworldDetailDistMult = detail * 0.1f;
            GUILayout.Space(12);
            world.ShowScriptedYmaps = GUILayout.Toggle(world.ShowScriptedYmaps, "Show scripted ymaps");
            timeFilter = GUILayout.Toggle(timeFilter, "Filter ymaps by time of day");
            weatherFilter = GUILayout.Toggle(weatherFilter, "Filter ymaps by weather");
            GUILayout.Space(12);
            var cache = source.Cache;
            bool mods = GUILayout.Toggle(cache.EnableMods, "Enable Mods");
            bool dlc = GUILayout.Toggle(cache.EnableDlc, "Enable DLC");
            var levels = cache.DlcNameList;
            string selected = preferredDlcLevel != null && levels.Contains(preferredDlcLevel)
                ? preferredDlcLevel : cache.SelectedDlc;
            if (string.IsNullOrEmpty(selected) && levels.Count > 0) selected = levels[levels.Count - 1];
            if (levels.Count > 0)
                DrawList("DLC Level", levels, Mathf.Max(0, levels.IndexOf(selected)), i =>
                {
                    selected = preferredDlcLevel = levels[i];
                });
            if (mods != cache.EnableMods || dlc != cache.EnableDlc || (dlc && selected != cache.SelectedDlc))
                QueueWorldReload(mods, dlc, selected);
        }
        else if (menu == Menu.Render)
        {
            var shaders = world.shaders;
            if (shaders != null && !unityWorldRendering)
            {
                shaders.wireframe = GUILayout.Toggle(shaders.wireframe, "Wireframe");
                shaders.AnisotropicFiltering = GUILayout.Toggle(shaders.AnisotropicFiltering, "Anisotropic filtering");
                DrawRenderMode(shaders);
            }
            world.renderhdtextures = GUILayout.Toggle(world.renderhdtextures, "HD textures");
            world.renderproxies = GUILayout.Toggle(world.renderproxies, "Show proxies");
            world.waitforchildrentoload = GUILayout.Toggle(world.waitforchildrentoload, "Wait for children to load");
            DrawClipPlanes(world.camera);
        }
        else if (menu == Menu.Helpers)
        {
            showPaths = GUILayout.Toggle(showPaths, "Show paths");
            if (world.shaders != null && !unityWorldRendering)
                world.shaders.PathsDepthClip = GUILayout.Toggle(world.shaders.PathsDepthClip, "Paths depth clip");
            else if (unityWorldRendering)
                unityPathsDepthClip = GUILayout.Toggle(unityPathsDepthClip, "Paths depth clip");
            showNavMeshes = GUILayout.Toggle(showNavMeshes, "Show nav meshes");
            world.renderskeletons = GUILayout.Toggle(world.renderskeletons, "Show skeletons");
            showSelectionBounds = GUILayout.Toggle(showSelectionBounds, "Show selection bounds");
            DrawList("Bounds style", BoundsStyles, Mathf.Max(0, Array.IndexOf(BoundsModes, world.boundsmode)),
                index => world.boundsmode = BoundsModes[index]);
            float range = Mathf.Sqrt(world.renderboundsmaxdist);
            range = DrawSlider("Bounds range", range, 1, 100, 1);
            world.renderboundsmaxdist = range * range;
            world.renderboundsclip = GUILayout.Toggle(world.renderboundsclip, "Bounds depth clip");
        }
        else
        {
            var shaders = world.shaders;
            if (shaders != null && !unityWorldRendering)
            {
                shaders.shadows = GUILayout.Toggle(shaders.shadows, "Shadows");
                shaders.deferred = GUILayout.Toggle(shaders.deferred, "Deferred shading");
                shaders.hdr = GUILayout.Toggle(shaders.hdr, "HDR rendering");
            }
            else if (unityWorldRendering)
            {
                unityShadows = GUILayout.Toggle(unityShadows, "Shadows");
                unityHdr = GUILayout.Toggle(unityHdr, "HDR rendering");
            }
            world.renderskydome = GUILayout.Toggle(world.renderskydome, "Skydome");
            world.renderlights = GUILayout.Toggle(world.renderlights, "HD lights");
            world.renderlodlights = GUILayout.Toggle(world.renderlodlights, "LOD lights");
            world.rendernaturalambientlight = GUILayout.Toggle(world.rendernaturalambientlight, "Natural ambient light");
            world.renderartificialambientlight = GUILayout.Toggle(world.renderartificialambientlight, "Artificial ambient light");
            GUILayout.Label($"Time of day   {minutes / 60:00}:{minutes % 60:00}");
            float time = GUILayout.HorizontalSlider(world.timeofday, 0, 23.99f);
            if (!Mathf.Approximately(time, world.timeofday)) world.SetTimeOfDay(time);
            if (GUILayout.Button(world.timerunning ? "Stop" : "Start")) world.timerunning = !world.timerunning;
            GUILayout.Label($"Time speed  {world.timespeed:0.###} min/sec");
            float speed = Mathf.Pow(world.timespeed / 128, 0.125f);
            float nextSpeed = GUILayout.HorizontalSlider(speed, 0, 1);
            if (nextSpeed != speed) world.timespeed = 128 * Mathf.Pow(nextSpeed, 8);
            bool controlTime = GUILayout.Toggle(world.controltimeofday, "Control time of day (right-drag)");
            if (controlTime && !world.controltimeofday) world.controllightdir = false;
            world.controltimeofday = controlTime;
            bool controlDirection = GUILayout.Toggle(world.controllightdir, "Control light direction (right-drag)");
            if (controlDirection && !world.controllightdir) world.controltimeofday = false;
            world.controllightdir = controlDirection;
            var weather = world.weather.WeatherTypes.Keys.ToArray();
            if (weather.Length > 0)
                DrawList("Weather", weather, Mathf.Max(0, Array.IndexOf(weather, world.weather.CurrentWeatherType?.Name)),
                    index => world.SetWeatherType(weather[index]));
            DrawList("Region", WeatherRegions, Mathf.Max(0, Array.IndexOf(WeatherRegions, world.weather.Region)),
                index => world.weather.Region = WeatherRegions[index]);
            DrawCloudControls(world);
        }
        GUILayout.EndScrollView();
        if (menu == Menu.View)
        {
            statusBar = GUILayout.Toggle(statusBar, "Status bar");
            errorConsole = GUILayout.Toggle(errorConsole, "Error console");
            if (errorConsole) GUILayout.Label(lastArchiveWarning ?? "No archive errors.");
            showToolbar = GUILayout.Toggle(showToolbar, "Show Toolbar (T)");
        }
        GUILayout.EndArea();
        menuTextFocused = !string.IsNullOrEmpty(GUI.GetNameOfFocusedControl());
    }

    private void DrawRenderMode(ShaderManager shaders)
    {
        int selected = shaders.RenderMode switch
        {
            WorldRenderMode.SingleTexture => 1,
            WorldRenderMode.VertexNormals => 2,
            WorldRenderMode.VertexTangents => 3,
            WorldRenderMode.VertexColour => 3 + shaders.RenderVertexColourIndex,
            WorldRenderMode.TextureCoord => 6 + shaders.RenderTextureCoordIndex,
            _ => 0
        };
        DrawList("Render mode", RenderModes, selected, index =>
        {
            shaders.RenderMode = index switch
            {
                0 => WorldRenderMode.Default,
                1 => WorldRenderMode.SingleTexture,
                2 => WorldRenderMode.VertexNormals,
                3 => WorldRenderMode.VertexTangents,
                <= 6 => WorldRenderMode.VertexColour,
                _ => WorldRenderMode.TextureCoord
            };
            if (index >= 7) shaders.RenderTextureCoordIndex = index - 6;
            else if (index >= 4) shaders.RenderVertexColourIndex = index - 3;
        });
        if (shaders.RenderMode != WorldRenderMode.SingleTexture) return;
        DrawList("Tex sampler", TextureSamplerNames, Mathf.Max(0, Array.IndexOf(TextureSamplers, shaders.RenderTextureSampler)),
            index => shaders.RenderTextureSampler = TextureSamplers[index]);
        DrawList("Tex coords", TextureCoordinates, shaders.RenderTextureSamplerCoord - 1,
            index => shaders.RenderTextureSamplerCoord = index + 1);
    }

    private static float DrawSlider(string label, float value, float minimum, float maximum, float steps)
    {
        GUILayout.Label($"{label}  {value:0.0#}");
        float next = GUILayout.HorizontalSlider(value, minimum, maximum);
        return next == value ? value : Mathf.Round(next * steps) / steps;
    }

    private void DrawClipPlanes(CodeWalker.World.Camera camera)
    {
        GUILayout.Label("Near Clip:");
        GUI.SetNextControlName("NearClip");
        nearClipText = GUILayout.TextField(nearClipText ?? camera.ZNear.ToString(CultureInfo.InvariantCulture));
        GUILayout.Label("Far Clip:");
        GUI.SetNextControlName("FarClip");
        farClipText = GUILayout.TextField(farClipText ?? camera.ZFar.ToString(CultureInfo.InvariantCulture));
        if (ReadCoordinate(nearClipText, out float near) && near >= 0.001f && near <= 10 && near != camera.ZNear)
        {
            camera.ZNear = near;
            camera.UpdateProj = true;
        }
        if (ReadCoordinate(farClipText, out float far) && far >= 100 && far <= 100000 && far != camera.ZFar)
        {
            camera.ZFar = far;
            camera.UpdateProj = true;
        }
    }

    private void DrawCloudControls(CodeWalker.Rendering.Renderer world)
    {
        var fragments = world.clouds.HatManager?.CloudHatFrags;
        if (fragments != null && fragments.Length > 0)
        {
            var names = fragments.Select(fragment => fragment.Name).ToArray();
            DrawList("Clouds", names, Mathf.Max(0, Array.IndexOf(names, world.individualcloudfrag)),
                index => world.individualcloudfrag = names[index]);
        }
        var settings = world.clouds.AnimSettings?.Values.ToArray();
        if (settings == null || settings.Length == 0) return;
        cloudParam = Mathf.Clamp(cloudParam, 0, settings.Length - 1);
        DrawList("Cloud param", settings.Select(setting => setting.DisplayName).ToArray(),
            cloudParam, index => cloudParam = index);
        var current = settings[cloudParam];
        float range = current.MaxValue - current.MinValue;
        if (range <= 0) return;
        float oldStep = Mathf.InverseLerp(current.MinValue, current.MaxValue, current.CurrentValue) * 200;
        float step = GUILayout.HorizontalSlider(oldStep, 0, 200);
        if (step != oldStep) current.CurrentValue = current.MinValue + Mathf.Round(step) * range / 200;
    }

    private void DrawToolbar()
    {
        GUILayout.BeginArea(ToolbarArea, GUI.skin.box);
        GUILayout.BeginHorizontal();
        mouseSelect = GUILayout.Toggle(mouseSelect, new GUIContent("Select", "Select objects / Exit edit mode"));
        if (GUILayout.Button("Selection info window")) OpenMenu(Menu.Selection);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawJenkGen()
    {
        GUILayout.Label("JenkGen");
        GUILayout.Label("Input");
        GUI.SetNextControlName("JenkInput");
        jenkInput = GUILayout.TextField(jenkInput);
        jenkEncoding = GUILayout.Toolbar(jenkEncoding, JenkEncodings);
        var encoding = jenkEncoding == 0 ? JenkHashInputEncoding.UTF8 : JenkHashInputEncoding.ASCII;
        var hash = new JenkHash(jenkInput, encoding);
        GUILayout.Label("Hex");
        GUILayout.TextField(hash.HashHex);
        GUILayout.Label("Signed");
        GUILayout.TextField(hash.HashInt.ToString());
        GUILayout.Label("Unsigned");
        GUILayout.TextField(hash.HashUint.ToString());
    }

    private void OpenMenu(Menu tab)
    {
        if (menu == tab) return;
        menu = tab;
        menuScroll = Vector2.zero;
        expandedList = null;
        GUI.FocusControl(null);
    }

    private void CloseMenu()
    {
        if (menu == Menu.None) return;
        lastMenu = menu;
        menu = Menu.None;
        menuTextFocused = false;
        expandedList = null;
    }

    private void DrawList(string label, System.Collections.Generic.IList<string> items, int selected,
        System.Action<int> select)
    {
        if (GUILayout.Button($"{label}:  {items[selected]}  ▾"))
            expandedList = expandedList == label ? null : label;
        if (expandedList != label) return;
        for (int i = 0; i < items.Count; i++)
        {
            if (!GUILayout.Button(items[i])) continue;
            expandedList = null;
            select(i);
            break;
        }
    }

    private void ChangeCameraMode(string mode) => rendererWorld.SetCameraMode(mode);
}
