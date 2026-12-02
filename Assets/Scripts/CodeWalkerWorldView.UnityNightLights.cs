using System;
using System.Collections.Generic;
using CodeWalker.GameFiles;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class CodeWalkerWorldView
{
    private readonly Dictionary<YmapDistantLODLights, Mesh> unityNightLights = new();
    private MaterialPropertyBlock unityNightLightProperties;
    public int UnityNightLightDrawCount { get; private set; }
    private const int LocalLightGridWidth = 32;
    private const int LocalLightCellSize = 64;
    private const int LocalLightCellLimit = 32;
    private const int LocalLightLimit = 8192;
    private readonly int[] localLightCells = new int[LocalLightGridWidth * LocalLightGridWidth * (LocalLightCellLimit + 1)];
    private readonly LocalLight[] localLights = new LocalLight[LocalLightLimit];
    private readonly List<(LocalLight Light, float Rank)> lightCandidates = new();
    private ComputeBuffer localLightBuffer;
    private ComputeBuffer localLightGridBuffer;
    public int UnityLocalLightCount { get; private set; }

    private struct LocalLight
    {
        public Vector4 PositionRadius, ColourFalloff, DirectionOuter, Shape;

        public LocalLight(Vector3 position, float radius, Vector3 colour, float exponent, Vector3 direction,
            float innerAngle, float outerAngle, float capsuleExtent)
        {
            PositionRadius = new Vector4(position.x, position.y, position.z, radius);
            ColourFalloff = new Vector4(colour.x, colour.y, colour.z, exponent);
            DirectionOuter = new Vector4(direction.x, direction.y, direction.z, outerAngle);
            Shape = new Vector4(innerAngle, capsuleExtent, 0, 0);
        }
    }

    private void BindUnityLocalLights(CodeWalker.World.Camera camera, IReadOnlyList<YmapEntityDef> entities)
    {
        UnityLocalLightCount = 0;
        if (!rendererWorld.renderlodlights && !rendererWorld.renderlights) return;
        lightCandidates.Clear();
        var eye = ToUnity(camera.Position);
        var forward = ToUnity(camera.ViewDirection);
        if (rendererWorld.renderlodlights)
        {
            foreach (var map in visibleMaps.Values)
            {
                var lights = map.LODLights?.LodLights;
                if (lights == null) continue;
                foreach (var light in lights)
                {
                    if (light == null || !light.Enabled || light.Falloff <= 0) continue;
                    var position = ToUnity(light.Position);
                    var offset = position - eye;
                    float depth = Vector3.Dot(offset, forward);
                    if (depth < -light.Falloff || offset.sqrMagnitude > 1200 * 1200) continue;
                    var color = light.Colour;
                    float rank = offset.sqrMagnitude * (depth < 0 ? 2 : 1) / Mathf.Max(12, light.Falloff);
                    float power = 96 * color.A / (255f * 255f);
                    var direction = ToUnity(light.Direction).normalized;
                    bool spot = light.Type == CodeWalker.GameFiles.LightType.Spot;
                    bool capsule = light.Type == CodeWalker.GameFiles.LightType.Capsule;
                    lightCandidates.Add((new LocalLight(position, light.Falloff,
                        new Vector3(color.R, color.G, color.B) * power, light.FalloffExponent, direction,
                        light.ConeInnerAngle * Mathf.PI / 255, spot ? light.ConeOuterAngleOrCapExt * Mathf.PI / 255 : 0,
                        capsule ? light.ConeOuterAngleOrCapExt * 0.25f : 0), rank));
                }
            }
        }
        if (rendererWorld.renderlights)
        {
            foreach (var entity in entities)
            {
                if (entity?.Archetype == null || (entity.Position - camera.Position).LengthSquared() > 1000 * 1000) continue;
                var drawable = source.Cache.TryGetDrawable(entity.Archetype);
                var attributes = (drawable as Drawable)?.LightAttributes?.data_items;
                if (attributes == null && drawable is FragDrawable fragment && fragment.OwnerFragment?.Drawable == fragment)
                    attributes = fragment.OwnerFragment.LightAttributes?.data_items;
                if (attributes == null) continue;
                foreach (var light in attributes)
                {
                    if (light == null || light.Falloff <= 0 || light.Intensity <= 0) continue;
                    var local = SharpDX.Vector3.Transform(light.Position, entity.Orientation);
                    var position = ToUnity(entity.Position + local);
                    var offset = position - eye;
                    if (Vector3.Dot(offset, forward) < -light.Falloff || offset.sqrMagnitude > 1000 * 1000) continue;
                    float power = 2 * light.Intensity / 255;
                    var color = new Vector3(light.ColorR, light.ColorG, light.ColorB) * power;
                    var direction = ToUnity(SharpDX.Vector3.Transform(light.Direction, entity.Orientation)).normalized;
                    bool spot = light.Type == CodeWalker.GameFiles.LightType.Spot;
                    bool capsule = light.Type == CodeWalker.GameFiles.LightType.Capsule;
                    float innerAngle = Mathf.Min(light.ConeInnerAngle, light.ConeOuterAngle) * Mathf.Deg2Rad;
                    float outerAngle = Mathf.Max(light.ConeInnerAngle, light.ConeOuterAngle) * Mathf.Deg2Rad;
                    float rank = offset.sqrMagnitude / Mathf.Max(12, light.Falloff * 3);
                    lightCandidates.Add((new LocalLight(position, light.Falloff, color, light.FalloffExponent,
                        direction, innerAngle, spot ? outerAngle : 0, capsule ? light.Extent.Length() : 0), rank));
                }
            }
        }
        lightCandidates.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        int count = Mathf.Min(lightCandidates.Count, LocalLightLimit);
        if (count == 0) return;
        float x0 = (Mathf.Floor(eye.x / LocalLightCellSize) - LocalLightGridWidth / 2) * LocalLightCellSize;
        float z0 = (Mathf.Floor(eye.z / LocalLightCellSize) - LocalLightGridWidth / 2) * LocalLightCellSize;
        Array.Clear(localLightCells, 0, localLightCells.Length);
        for (int i = 0; i < count; i++)
        {
            var light = localLights[i] = lightCandidates[i].Light;
            float radius = light.PositionRadius.w + light.Shape.y;
            int left = Mathf.Max(0, Mathf.FloorToInt((light.PositionRadius.x - radius - x0) / LocalLightCellSize));
            int right = Mathf.Min(LocalLightGridWidth - 1, Mathf.FloorToInt((light.PositionRadius.x + radius - x0) / LocalLightCellSize));
            int top = Mathf.Max(0, Mathf.FloorToInt((light.PositionRadius.z - radius - z0) / LocalLightCellSize));
            int bottom = Mathf.Min(LocalLightGridWidth - 1, Mathf.FloorToInt((light.PositionRadius.z + radius - z0) / LocalLightCellSize));
            for (int z = top; z <= bottom; z++)
            for (int x = left; x <= right; x++)
            {
                int cell = (x + z * LocalLightGridWidth) * (LocalLightCellLimit + 1);
                int cellCount = localLightCells[cell];
                if (cellCount >= LocalLightCellLimit) continue;
                localLightCells[cell + 1 + cellCount] = i;
                localLightCells[cell] = cellCount + 1;
            }
        }
        UnityLocalLightCount = count;
        localLightBuffer ??= new ComputeBuffer(LocalLightLimit, 64);
        localLightGridBuffer ??= new ComputeBuffer(localLightCells.Length, sizeof(int));
        localLightBuffer.SetData(localLights, 0, 0, count);
        localLightGridBuffer.SetData(localLightCells);
        unityWorldCommands.SetGlobalInt("_CodeWalkerLocalLightCount", count);
        unityWorldCommands.SetGlobalInt("_CodeWalkerLightCellStride", LocalLightCellLimit + 1);
        unityWorldCommands.SetGlobalBuffer("_CodeWalkerLocalLights", localLightBuffer);
        unityWorldCommands.SetGlobalBuffer("_CodeWalkerLocalLightCells", localLightGridBuffer);
        unityWorldCommands.SetGlobalVector("_CodeWalkerLightGrid", new Vector4(x0, z0, LocalLightCellSize, LocalLightGridWidth));
    }

    private void DrawUnityNightLights(Matrix4x4 cameraPose)
    {
        UnityNightLightDrawCount = 0;
        if (viewMode != ViewMode.World || !rendererWorld.renderlodlights || !rendererWorld.renderdistlodlights ||
            !rendererWorld.timecycle.IsNightTime) return;
        unityNightLightProperties ??= new MaterialPropertyBlock();
        unityNightLightProperties.SetVector("_CoronaViewer", cameraPose.GetColumn(3));
        unityNightLightProperties.SetVector("_CoronaRight", cameraPose.GetColumn(0));
        unityNightLightProperties.SetVector("_CoronaUp", cameraPose.GetColumn(1));
        foreach (var map in visibleMaps.Values)
        {
            var lights = map.DistantLODLights;
            if (lights?.positions == null || lights.colours == null) continue;
            if (!unityNightLights.TryGetValue(lights, out var mesh))
            {
                mesh = CreateNightLightMesh(lights);
                unityNightLights.Add(lights, mesh);
            }
            if (mesh == null) continue;
            unityWorldCommands.DrawMesh(mesh, Matrix4x4.identity, unityWorldMaterial, 0, 7, unityNightLightProperties);
            UnityNightLightDrawCount++;
        }
    }

    private static Mesh CreateNightLightMesh(YmapDistantLODLights lights)
    {
        int length = Math.Min(lights.positions.Length, lights.colours.Length);
        if (length == 0) return null;
        var vertices = new Vector3[length * 4];
        var colors = new Color32[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var indices = new int[length * 6];
        for (int i = 0; i < length; i++)
        {
            int vertex = i * 4, index = i * 6;
            var position = ToUnity(lights.positions[i].ToVector3());
            uint value = lights.colours[i];
            var color = new Color32((byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24));
            for (int j = 0; j < 4; j++)
            {
                vertices[vertex + j] = position;
                colors[vertex + j] = color;
                uv[vertex + j] = new Vector2((j & 1) * 2 - 1, ((j >> 1) & 1) * 2 - 1);
            }
            indices[index] = vertex;
            indices[index + 1] = vertex + 2;
            indices[index + 2] = vertex + 1;
            indices[index + 3] = vertex + 1;
            indices[index + 4] = vertex + 2;
            indices[index + 5] = vertex + 3;
        }
        var mesh = new Mesh { name = "CodeWalker distant light coronas",
            indexFormat = vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
            vertices = vertices, colors32 = colors, uv = uv, triangles = indices };
        mesh.UploadMeshData(true);
        return mesh;
    }

    private void ClearUnityNightLights()
    {
        foreach (var mesh in unityNightLights.Values) Destroy(mesh);
        unityNightLights.Clear();
        localLightBuffer?.Release();
        localLightGridBuffer?.Release();
        localLightBuffer = localLightGridBuffer = null;
        UnityNightLightDrawCount = 0;
        UnityLocalLightCount = 0;
    }
}
