using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

public sealed partial class CodeWalkerWorldView
{
    private const int UnityShadowSize = 1536;
    private const int UnityGrazingShadowSize = 2560;
    private const int UnityFarShadowSize = 2048;
    private const float UnityShadowFrustumEnd = 420;
    private const float UnityGrazingShadowFrustumEnd = 240;
    private const float UnityShadowDistance = 1500;
    private const float UnityFarShadowFrustumEnd = 1800;
    private const float UnityFarShadowDistance = 5300;
    private const float UnityMaxShadowCasterDistance = 3000;
    private bool unityShadows = true;
    private bool unityShadowsActive;
    private RenderTexture unityShadowTexture;
    private RenderTexture unityGrazingShadowTexture;
    private GraphicsFormat unityShadowFormat;
    private CommandBuffer unityShadowCommands;
    private RenderTexture unityFarShadowTexture;
    private CommandBuffer unityFarShadowCommands;
    private Matrix4x4 unityShadowSpace, unityFarShadowSpace;
    private Mesh lastShadowMesh;
    private Matrix4x4 lastShadowMatrix;
    private bool lastNearShadowVisible, lastFarShadowVisible;
    public int UnityShadowDrawCount { get; private set; }

    private void PrepareUnityShadows(CodeWalker.World.Camera camera, Vector3 direction)
    {
        UnityShadowDrawCount = 0;
        lastShadowMesh = null;
        unityShadowCommands?.Clear();
        unityFarShadowCommands?.Clear();
        if (unityShadowFormat == GraphicsFormat.None)
        {
            if (SystemInfo.IsFormatSupported(GraphicsFormat.R16_UNorm, GraphicsFormatUsage.Render) &&
                SystemInfo.IsFormatSupported(GraphicsFormat.R16_UNorm, GraphicsFormatUsage.Sample))
                unityShadowFormat = GraphicsFormat.R16_UNorm;
            else if (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf))
                unityShadowFormat = GraphicsFormat.R16_SFloat;
        }
        unityShadowsActive = unityShadows && viewMode == ViewMode.World && direction.sqrMagnitude > 0.0001f &&
            unityShadowFormat != GraphicsFormat.None;
        unityWorldCommands.SetGlobalFloat("_CodeWalkerShadows", unityShadowsActive ? 1 : 0);
        if (!unityShadowsActive) return;
        // At grazing light angles a low caster can project across several shadow texels.
        float elevation = direction.normalized.y;
        float contactStrength = unityShadowFormat == GraphicsFormat.R16_UNorm
            ? 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.22f, 0.31f, elevation)) : 0;
        unityWorldCommands.SetGlobalFloat("_CodeWalkerContactShadows", contactStrength);
        RenderTexture nearTexture;
        if (contactStrength > 0)
        {
            if (unityGrazingShadowTexture == null)
                unityGrazingShadowTexture = CreateUnityShadowTexture("CodeWalker grazing shadows", UnityGrazingShadowSize);
            nearTexture = unityGrazingShadowTexture;
        }
        else
        {
            if (unityShadowTexture == null)
                unityShadowTexture = CreateUnityShadowTexture("CodeWalker directional shadows", UnityShadowSize);
            nearTexture = unityShadowTexture;
        }
        if (unityFarShadowTexture == null) unityFarShadowTexture = CreateUnityShadowTexture("CodeWalker distant shadows", UnityFarShadowSize);

        var forward = -direction.normalized;
        var right = Vector3.Cross(Vector3.up, forward).normalized;
        if (right.sqrMagnitude < 0.001f) right = Vector3.right;
        var up = Vector3.Cross(forward, right);
        unityFarShadowSpace = SetupUnityShadowMap(unityFarShadowCommands, unityFarShadowTexture, camera,
            right, up, forward, UnityFarShadowFrustumEnd, UnityFarShadowDistance, true);
        float nearEnd = Mathf.Lerp(UnityShadowFrustumEnd, UnityGrazingShadowFrustumEnd, contactStrength);
        unityShadowSpace = SetupUnityShadowMap(unityShadowCommands, nearTexture, camera,
            right, up, forward, nearEnd, UnityShadowDistance, false);
    }

    private static Vector3 FitUnityShadowFrustum(CodeWalker.World.Camera camera, Vector3 lightRight,
        Vector3 lightUp, Vector3 lightForward, float end, out float extent)
    {
        Vector3 view = ToUnity(camera.ViewDirection).normalized;
        Vector3 side = Vector3.Cross(ToUnity(camera.UpDirection), view).normalized;
        Vector3 up = Vector3.Cross(view, side);
        bool orthographic = camera.IsOrthographic || camera.IsMapView;
        float halfHeight = orthographic ? camera.OrthographicSize * 0.5f : end * Mathf.Tan(camera.FieldOfView * 0.5f);
        float halfWidth = halfHeight * camera.AspectRatio;
        Vector3 farCenter = view * end;
        Vector3 halfSide = side * halfWidth;
        Vector3 halfUp = up * halfHeight;
        float cornerRadius = Mathf.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight);
        float diagonalRadius = orthographic ? cornerRadius : cornerRadius * 0.5f;
        extent = Mathf.Max(cornerRadius, Mathf.Sqrt(end * end * 0.25f + diagonalRadius * diagonalRadius)) * 1.02f;

        Vector3 center = ToUnity(camera.Position);
        center += lightRight * ShadowFrustumMidpoint(lightRight, farCenter, halfSide, halfUp, orthographic);
        center += lightUp * ShadowFrustumMidpoint(lightUp, farCenter, halfSide, halfUp, orthographic);
        center += lightForward * ShadowFrustumMidpoint(lightForward, farCenter, halfSide, halfUp, orthographic);
        return center;
    }

    private static float ShadowFrustumMidpoint(Vector3 axis, Vector3 farCenter, Vector3 halfSide,
        Vector3 halfUp, bool orthographic)
    {
        float far = Vector3.Dot(axis, farCenter);
        float radius = Mathf.Abs(Vector3.Dot(axis, halfSide)) + Mathf.Abs(Vector3.Dot(axis, halfUp));
        float nearRadius = orthographic ? radius : 0;
        return (Mathf.Min(-nearRadius, far - radius) + Mathf.Max(nearRadius, far + radius)) * 0.5f;
    }

    private RenderTexture CreateUnityShadowTexture(string name, int size)
    {
        var texture = new RenderTexture(new RenderTextureDescriptor(size, size, unityShadowFormat, 24))
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.Create();
        return texture;
    }

    private Matrix4x4 SetupUnityShadowMap(CommandBuffer commands, RenderTexture texture, CodeWalker.World.Camera camera,
        Vector3 right, Vector3 up, Vector3 forward, float frustumEnd, float distance, bool far)
    {
        Vector3 center = FitUnityShadowFrustum(camera, right, up, forward, frustumEnd, out float extent);
        float texel = 2 * extent / texture.width;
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
        unityWorldCommands.SetGlobalFloat(prefix + "Size", texture.width);

        var space = Matrix4x4.identity;
        right /= extent;
        up /= extent;
        forward /= distance;
        space.SetRow(0, new Vector4(right.x, right.y, right.z, -Vector3.Dot(origin, right)));
        space.SetRow(1, new Vector4(up.x, up.y, up.z, -Vector3.Dot(origin, up)));
        space.SetRow(2, new Vector4(forward.x, forward.y, forward.z, -Vector3.Dot(origin, forward)));
        return space;
    }

    private bool CanCastUnityWorldShadow(CodeWalker.GameFiles.YmapEntityDef entity)
    {
        if (!unityShadowsActive || entity.MloParent != null) return false;
        var offset = entity.Position + entity.BSCenter - rendererWorld.camera.Position;
        float range = UnityMaxShadowCasterDistance + Mathf.Max(0, entity.BSRadius);
        return offset.LengthSquared() <= range * range;
    }

    private void SubmitUnityShadow(Mesh mesh, Matrix4x4 matrix, int surface)
    {
        if (!unityShadowsActive) return;
        if (lastShadowMesh != mesh || !lastShadowMatrix.Equals(matrix))
        {
            lastShadowMesh = mesh;
            lastShadowMatrix = matrix;
            var bounds = mesh.bounds;
            lastNearShadowVisible = ShadowVolumeContains(unityShadowSpace * matrix, bounds);
            lastFarShadowVisible = ShadowVolumeContains(unityFarShadowSpace * matrix, bounds);
        }
        if (lastNearShadowVisible)
        {
            unityShadowCommands.DrawMesh(mesh, matrix, unityWorldMaterial, surface, 6, unitySurfaceProperties);
            UnityShadowDrawCount++;
        }
        if (lastFarShadowVisible)
        {
            unityFarShadowCommands.DrawMesh(mesh, matrix, unityWorldMaterial, surface, 6, unitySurfaceProperties);
            UnityShadowDrawCount++;
        }
    }

    private static bool ShadowVolumeContains(Matrix4x4 transform, Bounds bounds)
    {
        Vector3 center = transform.MultiplyPoint3x4(bounds.center);
        Vector3 e = bounds.extents;
        float x = Mathf.Abs(transform.m00) * e.x + Mathf.Abs(transform.m01) * e.y + Mathf.Abs(transform.m02) * e.z;
        float y = Mathf.Abs(transform.m10) * e.x + Mathf.Abs(transform.m11) * e.y + Mathf.Abs(transform.m12) * e.z;
        float z = Mathf.Abs(transform.m20) * e.x + Mathf.Abs(transform.m21) * e.y + Mathf.Abs(transform.m22) * e.z;
        return Mathf.Abs(center.x) <= 1.02f + x && Mathf.Abs(center.y) <= 1.02f + y &&
            center.z + z >= -0.02f && center.z - z <= 1.02f;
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
        if (unityGrazingShadowTexture != null)
        {
            unityGrazingShadowTexture.Release();
            Destroy(unityGrazingShadowTexture);
            unityGrazingShadowTexture = null;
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
