using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

public sealed partial class CodeWalkerWorldView
{
    private readonly List<(Vector3 Position, string Name)> worldMarkers = new();
    private string locatePosition = "";
    private string markerLines = "";
    private string markerMessage;
    private bool showLocator = true;

    private void DrawMarkersTab()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Locate: X, Y, Z");
        showLocator = GUILayout.Toggle(showLocator, "Show marker");
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUI.SetNextControlName("LocatePosition");
        locatePosition = GUILayout.TextField(locatePosition);
        if (GUILayout.Button("Go to", GUILayout.Width(60)) && ReadMarker(locatePosition, out var location, out _))
            GoToMarker(location);
        GUILayout.EndHorizontal();
        var cameraPosition = rendererWorld.camera.Position;
        GUILayout.Label("Current camera position:");
        GUILayout.TextField(FormattablePosition(cameraPosition.X, cameraPosition.Y, cameraPosition.Z));
        GUILayout.Label("Multi-find: X, Y, Z, Name");
        GUI.SetNextControlName("MarkerLines");
        markerLines = GUILayout.TextArea(markerLines, GUILayout.MinHeight(160));
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Add markers")) AddMarkerLines();
        if (GUILayout.Button("Clear markers")) ClearWorldMarkers();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Add current pos")) AddWorldMarker(cameraPosition, "Marker");
        if (GUILayout.Button("Default markers")) LoadDefaultMarkers();
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Add selection")) AddSelectionMarker();
        if (markerMessage != null) GUILayout.Label(markerMessage);
        foreach (var marker in worldMarkers)
            if (GUILayout.Button(marker.Name)) GoToMarker(marker.Position);
    }

    private void AddSelectionMarker()
    {
        if (selectedEntity != null) AddWorldMarker(selectedEntity.Position, selectedEntity.Name);
    }

    private void LoadDefaultMarkers()
    {
        ClearWorldMarkers();
        markerLines = DefaultMarkerLines;
        AddMarkerLines();
    }

    private void AddWorldMarker(SharpDX.Vector3 point, string name)
    {
        worldMarkers.Add((new Vector3(point.X, point.Y, point.Z), name));
        if (markerLines.Length > 0 && !markerLines.EndsWith("\n")) markerLines += "\n";
        markerLines += $"{FormattablePosition(point.X, point.Y, point.Z)}, {name}\n";
    }

    private void ClearWorldMarkers()
    {
        worldMarkers.Clear();
        markerLines = "";
        markerMessage = null;
    }

    private void AddMarkerLines()
    {
        int invalid = 0;
        foreach (string line in markerLines.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (ReadMarker(line, out var point, out string name)) worldMarkers.Add((point, name));
            else invalid++;
        }
        markerMessage = invalid == 0 ? null : $"Invalid coordinates on {invalid} line(s).";
    }

    private static string FormattablePosition(float x, float y, float z) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.###}, {1:0.###}, {2:0.###}", x, y, z);

    private static bool ReadMarker(string source, out Vector3 position, out string name)
    {
        position = default;
        name = "Marker";
        var fields = source.Split(new[] { ',' }, 4);
        if (fields.Length < 3 || !ReadCoordinate(fields[0], out float x)
            || !ReadCoordinate(fields[1], out float y) || !ReadCoordinate(fields[2], out float z)) return false;
        position = new Vector3(x, y, z);
        if (fields.Length == 4 && !string.IsNullOrWhiteSpace(fields[3])) name = fields[3].Trim();
        return true;
    }

    private static bool ReadCoordinate(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private void GoToMarker(Vector3 gamePosition) =>
        transform.position = new Vector3(gamePosition.x, gamePosition.z, gamePosition.y);

    private void DrawMarkersOverlay()
    {
        foreach (var marker in worldMarkers)
            DrawMarker(marker.Position, marker.Name);
        if (showLocator && ReadMarker(locatePosition, out var point, out _))
            DrawMarker(point, "Locator");
    }

    private void DrawMarker(Vector3 position, string label)
    {
        var camera = rendererWorld.camera;
        var offset = new SharpDX.Vector3(position.x, position.y, position.z) - camera.Position;
        var clip = SharpDX.Vector4.Transform(new SharpDX.Vector4(offset, 1), camera.ViewProjMatrix);
        if (clip.W <= 0) return;
        float x = clip.X / clip.W, y = clip.Y / clip.W, z = clip.Z / clip.W;
        if (Mathf.Abs(x) > 1 || Mathf.Abs(y) > 1 || z < 0 || z > 1) return;
        float height = unityWorldRendering ? Screen.height : Mathf.Min(Screen.height, Screen.width * (Height / (float)Width));
        float width = unityWorldRendering ? Screen.width : height * Width / Height;
        GUI.Label(new Rect((Screen.width + x * width) / (2 * UiScale),
            (Screen.height - y * height) / (2 * UiScale), 160, 26), "◆ " + label);
    }
}
