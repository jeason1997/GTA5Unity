using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class CodeWalkerWorldView
{
    private const int UnityShadowSize = 1024;
    private const float UnityShadowExtent = 490;
    private const float UnityShadowDistance = 1500;
    private bool unityShadows = true;
    private bool unityShadowsActive;
    private RenderTexture unityShadowTexture;
    private CommandBuffer unityShadowCommands;
    public int UnityShadowDrawCount { get; private set; }

    private void PrepareUnityShadows(CodeWalker.World.Camera camera, Vector3 direction)
    {
        UnityShadowDrawCount = 0;
        unityShadowCommands?.Clear();
        unityShadowsActive = unityShadows && viewMode == ViewMode.World && direction.sqrMagnitude > 0.0001f &&
            SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf);
        unityWorldCommands.SetGlobalFloat("_CodeWalkerShadows", unityShadowsActive ? 1 : 0);
        if (!unityShadowsActive) return;
        if (unityShadowTexture == null)
        {
            unityShadowTexture = new RenderTexture(UnityShadowSize, UnityShadowSize, 24,
                RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear)
            {
                name = "CodeWalker directional shadows",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            unityShadowTexture.Create();
        }

        var forward = -direction.normalized;
        var right = Vector3.Cross(Vector3.up, forward).normalized;
        if (right.sqrMagnitude < 0.001f) right = Vector3.right;
        var up = Vector3.Cross(forward, right);
        var heading = Vector3.ProjectOnPlane(ToUnity(camera.ViewDirection), Vector3.up).normalized;
        var center = ToUnity(camera.Position) + heading * 160;
        float texel = 2 * UnityShadowExtent / UnityShadowSize;
        center += right * (Mathf.Round(Vector3.Dot(center, right) / texel) * texel - Vector3.Dot(center, right));
        center += up * (Mathf.Round(Vector3.Dot(center, up) / texel) * texel - Vector3.Dot(center, up));
        var origin = center - forward * (UnityShadowDistance * 0.5f);

        unityShadowCommands.SetRenderTarget(unityShadowTexture);
        unityShadowCommands.ClearRenderTarget(true, true, Color.white);
        unityShadowCommands.SetGlobalVector("_CodeWalkerShadowOrigin", origin);
        unityShadowCommands.SetGlobalVector("_CodeWalkerShadowRight", right / UnityShadowExtent);
        unityShadowCommands.SetGlobalVector("_CodeWalkerShadowUp", up / UnityShadowExtent);
        unityShadowCommands.SetGlobalVector("_CodeWalkerShadowDepth", forward / UnityShadowDistance);
        unityShadowCommands.SetGlobalVector("_CodeWalkerWind", ToShaderVector(rendererWorld.CurrentWindVector));
        unityWorldCommands.SetGlobalTexture("_CodeWalkerShadowMap", unityShadowTexture);
    }

    private void SubmitUnityShadow(Mesh mesh, Matrix4x4 matrix, int surface)
    {
        if (!unityShadowsActive) return;
        unityShadowCommands.DrawMesh(mesh, matrix, unityWorldMaterial, surface, 6, unitySurfaceProperties);
        UnityShadowDrawCount++;
    }

    private void FinishUnityShadows()
    {
        if (unityShadowsActive)
            unityShadowCommands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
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
    }
}
