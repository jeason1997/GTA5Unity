using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class CodeWalkerWorldView
{
    private const int UnityShadowSize = 1024;
    private const float UnityShadowExtent = 490;
    private const float UnityShadowDistance = 1500;
    private const float UnityFarShadowExtent = 1950;
    private const float UnityFarShadowDistance = 5300;
    private bool unityShadows = true;
    private bool unityShadowsActive;
    private RenderTexture unityShadowTexture;
    private CommandBuffer unityShadowCommands;
    private RenderTexture unityFarShadowTexture;
    private CommandBuffer unityFarShadowCommands;
    public int UnityShadowDrawCount { get; private set; }

    private void PrepareUnityShadows(CodeWalker.World.Camera camera, Vector3 direction)
    {
        UnityShadowDrawCount = 0;
        unityShadowCommands?.Clear();
        unityFarShadowCommands?.Clear();
        unityShadowsActive = unityShadows && viewMode == ViewMode.World && direction.sqrMagnitude > 0.0001f &&
            SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf);
        unityWorldCommands.SetGlobalFloat("_CodeWalkerShadows", unityShadowsActive ? 1 : 0);
        if (!unityShadowsActive) return;
        if (unityShadowTexture == null) unityShadowTexture = CreateUnityShadowTexture("CodeWalker directional shadows");
        if (unityFarShadowTexture == null) unityFarShadowTexture = CreateUnityShadowTexture("CodeWalker distant shadows");

        var forward = -direction.normalized;
        var right = Vector3.Cross(Vector3.up, forward).normalized;
        if (right.sqrMagnitude < 0.001f) right = Vector3.right;
        var up = Vector3.Cross(forward, right);
        var heading = Vector3.ProjectOnPlane(ToUnity(camera.ViewDirection), Vector3.up).normalized;
        var eye = ToUnity(camera.Position);
        SetupUnityShadowMap(unityFarShadowCommands, unityFarShadowTexture, eye + heading * 1100,
            right, up, forward, UnityFarShadowExtent, UnityFarShadowDistance, true);
        SetupUnityShadowMap(unityShadowCommands, unityShadowTexture, eye + heading * 160,
            right, up, forward, UnityShadowExtent, UnityShadowDistance, false);
    }

    private static RenderTexture CreateUnityShadowTexture(string name)
    {
        var texture = new RenderTexture(UnityShadowSize, UnityShadowSize, 24,
            RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.Create();
        return texture;
    }

    private void SetupUnityShadowMap(CommandBuffer commands, RenderTexture texture, Vector3 center,
        Vector3 right, Vector3 up, Vector3 forward, float extent, float distance, bool far)
    {
        float texel = 2 * extent / UnityShadowSize;
        center += right * (Mathf.Round(Vector3.Dot(center, right) / texel) * texel - Vector3.Dot(center, right));
        center += up * (Mathf.Round(Vector3.Dot(center, up) / texel) * texel - Vector3.Dot(center, up));
        var origin = center - forward * (distance * 0.5f);
        commands.SetRenderTarget(texture);
        commands.ClearRenderTarget(true, true, Color.white);
        commands.SetGlobalVector("_CodeWalkerShadowOrigin", origin);
        commands.SetGlobalVector("_CodeWalkerShadowRight", right / extent);
        commands.SetGlobalVector("_CodeWalkerShadowUp", up / extent);
        commands.SetGlobalVector("_CodeWalkerShadowDepth", forward / distance);
        commands.SetGlobalVector("_CodeWalkerWind", ToShaderVector(rendererWorld.CurrentWindVector));
        string prefix = far ? "_CodeWalkerFarShadow" : "_CodeWalkerShadow";
        unityWorldCommands.SetGlobalVector(prefix + "Origin", origin);
        unityWorldCommands.SetGlobalVector(prefix + "Right", right / extent);
        unityWorldCommands.SetGlobalVector(prefix + "Up", up / extent);
        unityWorldCommands.SetGlobalVector(prefix + "Depth", forward / distance);
        unityWorldCommands.SetGlobalTexture(prefix + "Map", texture);
    }

    private void SubmitUnityShadow(Mesh mesh, Matrix4x4 matrix, int surface)
    {
        if (!unityShadowsActive) return;
        unityShadowCommands.DrawMesh(mesh, matrix, unityWorldMaterial, surface, 6, unitySurfaceProperties);
        unityFarShadowCommands.DrawMesh(mesh, matrix, unityWorldMaterial, surface, 6, unitySurfaceProperties);
        UnityShadowDrawCount++;
    }

    private void FinishUnityShadows()
    {
        if (unityShadowsActive)
            unityFarShadowCommands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
    }

    private void DisposeUnityShadows()
    {
        if (unityShadowCommands != null)
        {
            unityCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, unityShadowCommands);
            unityShadowCommands.Release();
            unityShadowCommands = null;
        }
        if (unityShadowTexture != null)
        {
            unityShadowTexture.Release();
            Destroy(unityShadowTexture);
            unityShadowTexture = null;
        }
        if (unityFarShadowCommands != null)
        {
            unityCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, unityFarShadowCommands);
            unityFarShadowCommands.Release();
            unityFarShadowCommands = null;
        }
        if (unityFarShadowTexture != null)
        {
            unityFarShadowTexture.Release();
            Destroy(unityFarShadowTexture);
            unityFarShadowTexture = null;
        }
    }
}
