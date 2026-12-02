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
    private Material unityToneMapping;
    private bool unityHdr = true;
    private Task loader;
    private Task graphicsLoader;
    private CancellationTokenSource cancellation;
    private volatile bool initialized;
    private volatile string status;
    private volatile string failure;
    private volatile string lastArchiveWarning;
    private Action pendingWorldReload;
    private bool reportedFailure;
    [SerializeField] private bool unityWorldRendering;
    private bool requestedNativeLastFrame;
    private bool legacyFrameAvailable;
    private int legacyGrassInstances;
    private float nativeHandoffDeadline;
    private float legacyHandoffDeadline;
    private int legacyHandoffGeometryTarget;
    private RenderTexture nativeHandoffFrame;
#if UNITY_EDITOR
    private bool captureRenderedEntities;
#endif

    private bool TrackRenderedEntities
    {
        get
        {
#if UNITY_EDITOR
            if (captureRenderedEntities) return true;
#endif
            return selectRequested;
        }
    }

    public int FramesPresented { get; private set; }
    public int GeometryCount => rendererWorld?.shaders?.RenderedGeometries ?? 0;
    public int VisibleMapCount => visibleMaps.Count;
    public int LoadedTextures => rendererWorld?.RenderableCache.LoadedTextureCount ?? 0;
    public bool LegacyGraphicsActive => graphics != null;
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
            unityCamera = GetComponent<UnityEngine.Camera>();
            rendererWorld = new MapRenderer(source.Cache, Width, Height);
            var toneShader = Resources.Load<UnityEngine.Shader>("CodeWalkerNativeToneMapping");
            if (toneShader != null && toneShader.isSupported)
                unityToneMapping = new Material(toneShader);
            rendererWorld.camera.FollowEntity = cameraEntity;
            ResetViewState();
            cancellation = new CancellationTokenSource();
            if (!unityWorldRendering) EnsureLegacyGraphics();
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
        StopUnityWorld();
        externalUnityTextures.Clear();
        ClearUnityWaterMeshes();
        ClearUnityOverlays();
        ClearUnityNightLights();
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

    private void EnsureLegacyGraphics()
    {
        if (graphics != null) return;
        graphics = new DXManager();
        graphics.Init(Width, Height);
        rendererWorld.AttachGraphics(graphics);
        presentation = new Material(frameShader);
        var token = cancellation.Token;
        graphicsLoader = Task.Run(() => StreamGraphics(token));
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
            rendererWorld.NativeHdr = unityWorldRendering && unityHdr && unityToneMapping != null;
            unityCamera.allowHDR = rendererWorld.NativeHdr;
            unityCamera.allowMSAA = unityWorldRendering;
            // CodeWalker's camera follows an entity in GTA's Z-up world. The Unity scene
            // camera supplies its pose so moving it changes visibility and original LOD selection.
            cameraEntity.Position = ToGame(transform.position);
            var view = SharpDX.Matrix.LookAtLH(DxVector.Zero, ToGame(transform.forward), ToGame(transform.up));
            cameraEntity.Orientation = SharpDX.Quaternion.RotationMatrix(SharpDX.Matrix.Transpose(view));

            source.Cache.BeginFrame();
            var elapsed = Time.unscaledDeltaTime;
            source.Space.Update(elapsed);
            int viewWidth = unityWorldRendering ? Mathf.Max(1, Mathf.RoundToInt(Height * unityCamera.aspect)) : Width;
            if (rendererWorld.camera.Width != viewWidth || rendererWorld.camera.Height != Height)
                rendererWorld.camera.OnWindowResize(viewWidth, Height);
            int mouseX = selectRequested ? Mathf.RoundToInt((selectionPoint.x + 1) * viewWidth / 2) : viewWidth / 2;
            int mouseY = selectRequested ? Mathf.RoundToInt((1 - selectionPoint.y) * Height / 2) : Height / 2;
            rendererWorld.Update(elapsed, mouseX, mouseY);
            if (unityWorldRendering)
            {
                if (legacyFrameAvailable) ReleaseNativeHandoffFrame();
                if (!requestedNativeLastFrame && legacyFrameAvailable && viewMode == ViewMode.World)
                    nativeHandoffDeadline = Time.realtimeSinceStartup + 8;
                requestedNativeLastFrame = true;
                DrawUnityWorld();
                if (nativeHandoffDeadline > 0 && ((UnityWorldMeshesReady &&
                    UnityGrassInstanceCount * 100 >= legacyGrassInstances * 95) ||
                    Time.realtimeSinceStartup >= nativeHandoffDeadline || viewMode != ViewMode.World))
                    nativeHandoffDeadline = 0;
                return;
            }
            if (requestedNativeLastFrame && nativeHandoffFrame != null)
            {
                legacyHandoffDeadline = Time.realtimeSinceStartup + 8;
                legacyHandoffGeometryTarget = Mathf.Max(1, UnityWorldDrawCount * 9 / 10);
            }
            requestedNativeLastFrame = false;
            nativeHandoffDeadline = 0;
            StopUnityWorld();
            EnsureLegacyGraphics();
            var context = graphics.context;
            graphics.SetDefaultRenderTarget(context);
            rendererWorld.BeginRender(context);
            rendererWorld.RenderSkyAndClouds();
            rendererWorld.RenderedDrawablesListEnable = TrackRenderedEntities;
            RenderViewMode();
            rendererWorld.RenderQueued();
            if (rendererWorld.boundsmode != BoundsShaderMode.None)
                rendererWorld.RenderBounds(MapSelectionMode.Entity);
            DrawSelectionBounds();
            rendererWorld.RenderFinalPass();
            rendererWorld.EndRender();
            if (graphics.Publish() && GeometryCount > 0)
            {
                legacyFrameAvailable = true;
                legacyGrassInstances = 0;
                foreach (var batch in rendererWorld.shaders.RenderInstBatches)
                    legacyGrassInstances += batch.Batch.InstanceCount;
                FramesPresented++;
                if (GeometryCount >= legacyHandoffGeometryTarget || Time.realtimeSinceStartup >= legacyHandoffDeadline)
                    ReleaseNativeHandoffFrame();
            }
        }
        catch (Exception error) { failure = error.ToString(); }
    }

    private void OnRenderImage(RenderTexture sourceImage, RenderTexture destination)
    {
        if (unityWorldRendering && !legacyFrameAvailable && UnityWorldDrawCount > 0 && viewMode == ViewMode.World)
        {
            if (nativeHandoffFrame == null || nativeHandoffFrame.width != sourceImage.width ||
                nativeHandoffFrame.height != sourceImage.height)
            {
                if (nativeHandoffFrame != null)
                {
                    nativeHandoffFrame.Release();
                    Destroy(nativeHandoffFrame);
                }
                nativeHandoffFrame = new RenderTexture(sourceImage.width, sourceImage.height, 0, RenderTextureFormat.ARGB32)
                    { name = "CodeWalker renderer handoff", filterMode = FilterMode.Bilinear };
            }
            if (rendererWorld.NativeHdr) PresentUnityHdr(sourceImage, nativeHandoffFrame);
            else Graphics.Blit(sourceImage, nativeHandoffFrame);
            Graphics.Blit(nativeHandoffFrame, destination);
            return;
        }
        if (!unityWorldRendering && nativeHandoffFrame != null)
        {
            Graphics.Blit(nativeHandoffFrame, destination);
            return;
        }
        if (unityWorldRendering && nativeHandoffDeadline > 0 && graphics != null && presentation != null)
        {
            PresentLegacyFrame(sourceImage, destination);
            return;
        }
        if (unityWorldRendering && rendererWorld?.NativeHdr == true)
        {
            PresentUnityHdr(sourceImage, destination);
            return;
        }
        if (unityWorldRendering || FramesPresented == 0 || presentation == null)
        {
            Graphics.Blit(sourceImage, destination);
            return;
        }
        PresentLegacyFrame(sourceImage, destination);
    }

    private void PresentLegacyFrame(RenderTexture sourceImage, RenderTexture destination)
    {
        float ratio = ((float)sourceImage.width / sourceImage.height) / ((float)Width / Height);
        presentation.SetVector("_UvScale", new Vector4(Mathf.Max(1, ratio), Mathf.Max(1, 1 / ratio), 0, 0));
        Graphics.Blit(graphics.OutputTexture, destination, presentation);
    }

    private void ReleaseNativeHandoffFrame()
    {
        if (nativeHandoffFrame == null) return;
        nativeHandoffFrame.Release();
        Destroy(nativeHandoffFrame);
        nativeHandoffFrame = null;
    }

    private void PresentUnityHdr(RenderTexture sourceImage, RenderTexture destination)
    {
        var descriptor = new RenderTextureDescriptor(128, 128, RenderTextureFormat.ARGBHalf, 0)
        {
            useMipMap = true,
            autoGenerateMips = false,
            sRGB = false
        };
        var luminance = RenderTexture.GetTemporary(descriptor);
        var display = RenderTexture.GetTemporary(sourceImage.width, sourceImage.height, 0, RenderTextureFormat.ARGB32);
        try
        {
            Graphics.Blit(sourceImage, luminance, unityToneMapping, 0);
            luminance.GenerateMips();
            unityToneMapping.SetTexture("_Luminance", luminance);
            display.filterMode = FilterMode.Bilinear;
            display.wrapMode = TextureWrapMode.Clamp;
            Graphics.Blit(sourceImage, display, unityToneMapping, 2);
            Graphics.Blit(display, destination, unityToneMapping, 1);
        }
        finally
        {
            RenderTexture.ReleaseTemporary(luminance);
            RenderTexture.ReleaseTemporary(display);
        }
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
        ReleaseNativeHandoffFrame();
        DisposeUnityWorld();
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
        if (unityToneMapping != null) Destroy(unityToneMapping);
        if (viewerSkin != null) Destroy(viewerSkin);
        visibleMaps.Clear();
    }
}
