using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using UnityEngine;
using MapRenderer = CodeWalker.Rendering.Renderer;
using DxVector = SharpDX.Vector3;

[RequireComponent(typeof(UnityEngine.Camera))]
[DisallowMultipleComponent]
public sealed partial class CodeWalkerWorldView : MonoBehaviour
{
    [SerializeField] private string gameDirectory;
    [SerializeField] private UnityEngine.Shader frameShader;
    private const int Width = 960, Height = 540;
    private readonly Dictionary<MetaHash, YmapFile> visibleMaps = new();
    private readonly Entity cameraEntity = new();
    private readonly Water water = new();
    private DXManager graphics;
    private MapRenderer rendererWorld;
    private GtaWorldSource source;
    private Material presentation;
    private Task loader;
    private Task graphicsLoader;
    private CancellationTokenSource cancellation;
    private volatile bool initialized;
    private volatile string status;
    private volatile string failure;
    private volatile string lastArchiveWarning;
    private Action pendingWorldReload;
    private bool reportedFailure;

    public int FramesPresented { get; private set; }
    public int GeometryCount => rendererWorld?.shaders?.RenderedGeometries ?? 0;
    public int VisibleMapCount => visibleMaps.Count;
    public int LoadedTextures => rendererWorld?.RenderableCache.LoadedTextureCount ?? 0;
    public string Failure => failure;

    private void OnEnable()
    {
        try
        {
            status = "Opening GTA V Enhanced archives...";
            failure = null;
            initialized = reportedFailure = false;
            FramesPresented = 0;
            var resourceRoot = Path.Combine(Application.streamingAssetsPath, "CodeWalker");
            PathUtil.WorkPath = PathUtil.AppPath = resourceRoot;
            source = new GtaWorldSource(gameDirectory,
                Path.Combine(Application.persistentDataPath, "CodeWalker", "ArchiveStartup"));
            graphics = new DXManager();
            graphics.Init(Width, Height);
            rendererWorld = new MapRenderer(source.Cache, graphics);
            rendererWorld.camera.FollowEntity = cameraEntity;
            ResetViewState();
            presentation = new Material(frameShader);
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            loader = Task.Run(() => LoadAndStream(token));
        }
        catch (Exception error) { failure = error.ToString(); }
    }

    private void LoadAndStream(CancellationToken token)
    {
        try
        {
            void Report(string message) { token.ThrowIfCancellationRequested(); status = message; }
            source.Initialize(Report, message =>
            {
                lastArchiveWarning = message;
                Debug.LogWarning("CodeWalker: " + message);
            }, token);
            LoadWorldEnvironment(Report);
            rendererWorld.SetTimeOfDay(12);
            rendererWorld.SetWeatherType("EXTRASUNNY");
            // WorldForm runs archive I/O and RenderableCache uploads on separate content threads.
            graphicsLoader = Task.Run(() => StreamGraphics(token));
            initialized = true;
            while (!token.IsCancellationRequested)
            {
                Interlocked.Exchange(ref pendingWorldReload, null)?.Invoke();
                if (!source.Pump(token)) token.WaitHandle.WaitOne(1);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { failure = error.ToString(); }
    }

    private void LoadWorldEnvironment(Action<string> report)
    {
        var cache = source.Cache;
        rendererWorld.timecycle.Init(cache, report);
        rendererWorld.weather.Init(cache, report, rendererWorld.timecycle);
        rendererWorld.clouds.Init(cache, report, rendererWorld.weather);
        water.Init(cache, report);
    }

    private void QueueWorldReload(bool mods, bool dlc, string level)
    {
        if (!initialized) return;
        initialized = false;
        selectedEntity = null;
        selectRequested = false;
        status = "Updating world archives...";
        Interlocked.Exchange(ref pendingWorldReload, () =>
        {
            void Report(string message)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                status = message;
            }
            var cache = source.Cache;
            bool changed = cache.SetModsEnabled(mods);
            changed |= cache.SetDlcLevel(level, dlc);
            if (changed)
            {
                LoadWorldEnvironment(Report);
                source.Space.Init(cache, Report);
                rendererWorld.SetTimeOfDay(rendererWorld.timeofday);
            }
            initialized = true;
        });
    }

    private void StreamGraphics(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
                if (!rendererWorld.ContentThreadProc()) token.WaitHandle.WaitOne(1);
        }
        catch (Exception error) { failure = error.ToString(); }
    }

    private static DxVector ToGame(Vector3 value) => new(value.x, value.z, value.y);

    private void LateUpdate()
    {
        if (failure != null)
        {
            if (!reportedFailure) Debug.LogError(failure, this);
            reportedFailure = true;
            return;
        }
        if (!initialized) return;
        try
        {
            ReadViewerInput();
            // CodeWalker's camera follows an entity in GTA's Z-up world. The Unity scene
            // camera supplies its pose so moving it changes visibility and original LOD selection.
            cameraEntity.Position = ToGame(transform.position);
            var view = SharpDX.Matrix.LookAtLH(DxVector.Zero, ToGame(transform.forward), ToGame(transform.up));
            cameraEntity.Orientation = SharpDX.Quaternion.RotationMatrix(SharpDX.Matrix.Transpose(view));

            source.Cache.BeginFrame();
            var elapsed = Time.unscaledDeltaTime;
            source.Space.Update(elapsed);
            int mouseX = selectRequested ? Mathf.RoundToInt((selectionPoint.x + 1) * Width / 2) : Width / 2;
            int mouseY = selectRequested ? Mathf.RoundToInt((1 - selectionPoint.y) * Height / 2) : Height / 2;
            rendererWorld.Update(elapsed, mouseX, mouseY);
            var context = graphics.context;
            graphics.SetDefaultRenderTarget(context);
            rendererWorld.BeginRender(context);
            rendererWorld.RenderSkyAndClouds();
            rendererWorld.RenderedDrawablesListEnable = selectRequested;
            RenderViewMode();
            rendererWorld.RenderQueued();
            if (rendererWorld.boundsmode != BoundsShaderMode.None)
                rendererWorld.RenderBounds(MapSelectionMode.Entity);
            DrawSelectionBounds();
            rendererWorld.RenderFinalPass();
            rendererWorld.EndRender();
            if (graphics.Publish() && GeometryCount > 0) FramesPresented++;
        }
        catch (Exception error) { failure = error.ToString(); }
    }

    private void OnRenderImage(RenderTexture sourceImage, RenderTexture destination)
    {
        if (FramesPresented == 0 || presentation == null)
        {
            Graphics.Blit(sourceImage, destination);
            return;
        }
        float ratio = ((float)sourceImage.width / sourceImage.height) / ((float)Width / Height);
        presentation.SetVector("_UvScale", new Vector4(Mathf.Max(1, ratio), Mathf.Max(1, 1 / ratio), 0, 0));
        Graphics.Blit(graphics.OutputTexture, destination, presentation);
    }

    private void OnGUI()
    {
        DrawViewerMenu();
        if (failure == null && initialized && FramesPresented > 0) return;
        GUI.Label(new Rect(16, 42, Mathf.Max(Screen.width - 32, 100), 100),
            failure != null ? "CodeWalker world failed to load. See the Unity Console." : status);
    }

    private void OnDisable()
    {
        cancellation?.Cancel();
        loader?.GetAwaiter().GetResult();
        graphicsLoader?.GetAwaiter().GetResult();
        initialized = false;
        loader = null;
        graphicsLoader = null;
        source?.Dispose();
        source = null;
        rendererWorld?.DeviceDestroyed();
        rendererWorld = null;
        graphics?.Dispose();
        graphics = null;
        cancellation?.Dispose();
        cancellation = null;
        pendingWorldReload = null;
        if (presentation != null) Destroy(presentation);
        if (viewerSkin != null) Destroy(viewerSkin);
        visibleMaps.Clear();
    }
}
