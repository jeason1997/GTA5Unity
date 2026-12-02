using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class CodeWalkerWorldView
{
    private enum UnitySurfaceKind { Opaque, Decal, Glass, Alpha, Emissive, NightOnly, Water, WaterFoam }

    private readonly struct DeferredUnitySurface
    {
        public readonly Mesh Mesh;
        public readonly Matrix4x4 Matrix;
        public readonly int Index;
        public readonly MaterialPropertyBlock Properties;
        public readonly UnitySurfaceKind Kind;
        public readonly float Distance;

        public DeferredUnitySurface(Mesh mesh, Matrix4x4 matrix, int index, MaterialPropertyBlock properties,
            UnitySurfaceKind kind, float distance)
        {
            Mesh = mesh;
            Matrix = matrix;
            Index = index;
            Properties = properties;
            Kind = kind;
            Distance = distance;
        }
    }

    private readonly List<DeferredUnitySurface> deferredUnitySurfaces = new();
    private readonly List<MaterialPropertyBlock> deferredUnityProperties = new();
    private static readonly HashSet<uint> UnityAlphaShaders = new()
    {
        2021887493, 1086592620, 1436689415, 4237650253, 1564459451, 763839200, 179247185,
        1314864030, 1478174766, 3733846327, 3174327089, 257450439, 2116642565, 298255408,
        181295180, 1896243360, 3724703640, 2161953435, 3203310712
    };
    private static readonly HashSet<uint> UnityGlassShaders = new()
    {
        3928756789, 4018753208, 2800545026, 1263059426, 3398951093, 1520288031, 3924045432,
        837003310, 485710087, 1359281054, 4237090538, 430314084, 2866652360, 2055615352,
        3096299666, 588619930
    };
    private static readonly HashSet<uint> UnityEmissiveShaders = new()
    {
        1332909972, 2072061694, 2635608835, 443538781, 2049580179, 1193295596, 1434302180,
        1897917258, 140448747, 1436689415, 179247185, 1314864030, 1478174766, 3733846327,
        3174327089, 3924045432, 837003310, 485710087, 2055615352, 2918136469, 2698880237
    };
    public int UnityTransparentDrawCount { get; private set; }
    public int UnityWaterSurfaceDrawCount { get; private set; }

    private static UnitySurfaceKind ClassifyUnitySurface(string name, uint shaderFile)
    {
        if (shaderFile is 1529202445 or 4064804434 or 2871265627 or 1507348828 or 3945561843 or 4234404348)
            return UnitySurfaceKind.Water;
        if (shaderFile is 1077877097 or 1471966282 or 3053856997 or 3066724854)
            return UnitySurfaceKind.WaterFoam;
        if (UnityGlassShaders.Contains(shaderFile)) return UnitySurfaceKind.Glass;
        if (UnityAlphaShaders.Contains(shaderFile)) return UnitySurfaceKind.Alpha;
        if (name.StartsWith("decal", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("normal_decal", StringComparison.OrdinalIgnoreCase)) return UnitySurfaceKind.Decal;
        if (name.StartsWith("emissivenight_geomnightonly", StringComparison.OrdinalIgnoreCase))
            return UnitySurfaceKind.NightOnly;
        if (name.StartsWith("emissive", StringComparison.OrdinalIgnoreCase)) return UnitySurfaceKind.Emissive;
        return UnitySurfaceKind.Opaque;
    }

    private MaterialPropertyBlock GetDeferredProperties()
    {
        int index = deferredUnitySurfaces.Count;
        if (index == deferredUnityProperties.Count) deferredUnityProperties.Add(new MaterialPropertyBlock());
        return deferredUnityProperties[index];
    }

    private void DrawDeferredUnitySurfaces()
    {
        UnityWaterSurfaceDrawCount = 0;
        deferredUnitySurfaces.Sort((a, b) => b.Distance.CompareTo(a.Distance));
        foreach (var surface in deferredUnitySurfaces)
        {
            if (surface.Kind != UnitySurfaceKind.Water) continue;
            unityWorldCommands.DrawMesh(surface.Mesh, surface.Matrix, unityWorldMaterial, surface.Index, 13, surface.Properties);
            UnityWaterSurfaceDrawCount++;
            UnityWorldDrawCount++;
        }
        foreach (var surface in deferredUnitySurfaces)
        {
            if (surface.Kind == UnitySurfaceKind.Water) continue;
            if (surface.Kind == UnitySurfaceKind.WaterFoam)
            {
                unityWorldCommands.DrawMesh(surface.Mesh, surface.Matrix, unityWorldMaterial, surface.Index, 14, surface.Properties);
                UnityWaterSurfaceDrawCount++;
                UnityWorldDrawCount++;
                continue;
            }
            unityWorldCommands.DrawMesh(surface.Mesh, surface.Matrix, unityWorldMaterial, surface.Index,
                surface.Kind == UnitySurfaceKind.Decal ? 8 : 9, surface.Properties);
            UnityWorldDrawCount++;
            UnityTransparentDrawCount++;
        }
    }
}
