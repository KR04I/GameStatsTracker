using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GameStatsTracker.Maps.Core;

public sealed class MapPreferences
{
    public HashSet<string> HiddenMarkers { get; set; } = [];
    public HashSet<string> HiddenCategories { get; set; } = [];
    public bool HideCompleted { get; set; }
    public double Zoom { get; set; } = 1;
    public double CenterU { get; set; } = 0.5;
    public double CenterV { get; set; } = 0.5;
}

public sealed class MapPreferenceRepository(string directory)
{
    private string FileName(string profileId, string gameId, string mapId) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { profileId, gameId, mapId })))) + ".json");

    public MapPreferences Load(string profileId, string gameId, string mapId)
    {
        try
        {
            string path = FileName(profileId, gameId, mapId);
            if (!File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024) return new();
            var value = JsonSerializer.Deserialize<MapPreferences>(File.ReadAllText(path), MapJson.Options);
            if (value is null || value.HiddenMarkers is null || value.HiddenCategories is null || !double.IsFinite(value.Zoom) ||
                value.Zoom is < 0.1 or > 20 || !double.IsFinite(value.CenterU) || !double.IsFinite(value.CenterV)) return new();
            return value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string profileId, string gameId, string mapId, MapPreferences preferences)
    {
        Directory.CreateDirectory(directory);
        string path = FileName(profileId, gameId, mapId);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, MapJson.Options));
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>One transform shared by drawing, hit-testing, dragging and placement.</summary>
public sealed class MapViewport
{
    public double ImageWidth { get; set; } = 1;
    public double ImageHeight { get; set; } = 1;
    public double Width { get; set; }
    public double Height { get; set; }
    public double Zoom { get; set; } = 1;
    public double CenterU { get; set; } = 0.5;
    public double CenterV { get; set; } = 0.5;
    public double Scale => Math.Min(Width / ImageWidth, Height / ImageHeight) * Zoom;
    public (double X, double Y) ToScreen(double u, double v) =>
        (Width / 2 + (u - CenterU) * ImageWidth * Scale, Height / 2 + (v - CenterV) * ImageHeight * Scale);
    public (double U, double V) FromScreen(double x, double y) =>
        (CenterU + (x - Width / 2) / (ImageWidth * Scale), CenterV + (y - Height / 2) / (ImageHeight * Scale));
    public void ZoomAt(double x, double y, double factor)
    {
        if (Scale <= 0) return;
        var before = FromScreen(x, y);
        Zoom = Math.Clamp(Zoom * factor, 0.1, 20);
        var after = FromScreen(x, y);
        CenterU += before.U - after.U;
        CenterV += before.V - after.V;
    }
}
