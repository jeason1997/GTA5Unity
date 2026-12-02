using System.Collections.Generic;
using CodeWalker.GameFiles;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class CodeWalkerWorldView
{
    private sealed class UnityOverlayEntry
    {
        public Mesh Lines, Surface;
        public int LastFrame;
    }

    private readonly Dictionary<object, UnityOverlayEntry> unityOverlays = new();
    private readonly List<object> expiredUnityOverlays = new();
    private bool unityPathsDepthClip = true;
    public int UnityOverlayDrawCount { get; private set; }

    private void DrawUnityWorldOverlays()
    {
        if (viewMode != ViewMode.World) return;
        var camera = rendererWorld.camera;
        if (showPaths)
        {
            visiblePaths.Clear();
            source.Space.GetVisibleYnds(camera, visiblePaths);
            foreach (var path in visiblePaths) DrawUnityPath(path);
        }
        if (showNavMeshes)
        {
            visibleNavMeshes.Clear();
            source.Space.GetVisibleYnvs(camera, collisionRange, visibleNavMeshes);
            foreach (var path in visibleNavMeshes) DrawUnityPath(path);
        }
        if (!rendererWorld.rendercollisionmeshes) return;
        visibleCollision.Clear();
        source.Space.GetVisibleBounds(camera, collisionRange, collisionLayers, visibleCollision);
        foreach (var item in visibleCollision)
        {
            var collision = source.Cache.GetYbn(item.Name);
            if (collision?.Loaded == true && collision.Bounds != null)
                DrawUnityCollision(collision.Bounds, Matrix4x4.identity);
        }
    }

    private void DrawUnityPath(BasePathData path)
    {
        if (!unityOverlays.TryGetValue(path, out var entry))
        {
            var lines = path.GetPathVertices();
            var surface = path.GetTriangleVertices();
            if ((lines == null || lines.Length == 0) && (surface == null || surface.Length == 0)) return;
            entry = new UnityOverlayEntry
            {
                Lines = CreateOverlayMesh(lines, MeshTopology.Lines),
                Surface = CreateOverlayMesh(surface, MeshTopology.Triangles)
            };
            unityOverlays.Add(path, entry);
        }
        entry.LastFrame = Time.frameCount;
        int pass = unityPathsDepthClip ? 4 : 5;
        SubmitUnityOverlay(entry.Surface, Matrix4x4.identity, pass);
        SubmitUnityOverlay(entry.Lines, Matrix4x4.identity, pass);
    }

    private void DrawUnityCollision(CodeWalker.GameFiles.Bounds bounds, Matrix4x4 matrix)
    {
        if (!unityOverlays.TryGetValue(bounds, out var entry))
        {
            var vertices = new List<EditorVertex>();
            AddCollisionTriangles(bounds, vertices);
            entry = new UnityOverlayEntry { Surface = CreateOverlayMesh(vertices.ToArray(), MeshTopology.Triangles) };
            unityOverlays.Add(bounds, entry);
        }
        entry.LastFrame = Time.frameCount;
        SubmitUnityOverlay(entry.Surface, matrix, 4);
    }

    private static void AddCollisionTriangles(CodeWalker.GameFiles.Bounds bounds, List<EditorVertex> vertices)
    {
        if (bounds is BoundComposite composite)
        {
            if (composite.Children?.data_items != null)
                foreach (var child in composite.Children.data_items) AddCollisionTriangles(child, vertices);
        }
        else if (bounds is BoundGeometry geometry && geometry.Polygons != null)
        {
            const uint color = 0x8CC9AE37;
            foreach (var polygon in geometry.Polygons)
            {
                if (polygon is not BoundPolygonTriangle triangle) continue;
                vertices.Add(new EditorVertex { Position = triangle.Vertex1, Colour = color });
                vertices.Add(new EditorVertex { Position = triangle.Vertex2, Colour = color });
                vertices.Add(new EditorVertex { Position = triangle.Vertex3, Colour = color });
            }
        }
    }

    private static Mesh CreateOverlayMesh(EditorVertex[] vertices, MeshTopology topology)
    {
        if (vertices == null || vertices.Length == 0) return null;
        var positions = new Vector3[vertices.Length];
        var colors = new Color32[vertices.Length];
        var indices = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            positions[i] = ToUnity(vertices[i].Position);
            uint color = vertices[i].Colour;
            colors[i] = new Color32((byte)color, (byte)(color >> 8), (byte)(color >> 16), (byte)(color >> 24));
            indices[i] = i;
        }
        var mesh = new Mesh { name = "CodeWalker map overlay",
            indexFormat = vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
            vertices = positions, colors32 = colors };
        mesh.SetIndices(indices, topology, 0);
        mesh.UploadMeshData(true);
        return mesh;
    }

    private void SubmitUnityOverlay(Mesh mesh, Matrix4x4 matrix, int pass)
    {
        if (mesh == null) return;
        unityWorldCommands.DrawMesh(mesh, matrix, unityWorldMaterial, 0, pass);
        UnityOverlayDrawCount++;
    }

    private void ClearUnityOverlays()
    {
        foreach (var entry in unityOverlays.Values)
        {
            Destroy(entry.Lines);
            Destroy(entry.Surface);
        }
        unityOverlays.Clear();
        UnityOverlayDrawCount = 0;
    }

    private void EvictUnityOverlays(int frame)
    {
        foreach (var pair in unityOverlays)
            if (frame - pair.Value.LastFrame > 240) expiredUnityOverlays.Add(pair.Key);
        foreach (var key in expiredUnityOverlays)
        {
            Destroy(unityOverlays[key].Lines);
            Destroy(unityOverlays[key].Surface);
            unityOverlays.Remove(key);
        }
        expiredUnityOverlays.Clear();
    }
}
