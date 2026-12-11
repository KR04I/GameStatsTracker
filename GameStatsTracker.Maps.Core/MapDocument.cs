using System.Text.Json;
using GameStatsTracker.Core.Statistics;

namespace GameStatsTracker.Maps.Core;

public sealed class MapDocument
{
    public int SchemaVersion { get; set; } = 1;
    public int ContentVersion { get; set; } = 1;
    public string GameId { get; set; } = "gta3-de";
    public string MapId { get; set; } = "liberty-city";
    public string Title { get; set; } = "Новая карта";
    public string BaseImage { get; set; } = "";
    public List<MapCategory> Categories { get; set; } = [];
    public List<MapMarker> Markers { get; set; } = [];
    public MapDocument Clone() => JsonSerializer.Deserialize<MapDocument>(JsonSerializer.Serialize(this, MapJson.Options), MapJson.Options)!;
}

public sealed class MapCategory
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Color { get; set; } = "#E6A15C";
    public string Symbol { get; set; } = "●";
}

public sealed class MapMarker
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = "Новый маркер";
    public string Description { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public double U { get; set; }
    public double V { get; set; }
    public List<string> Screenshots { get; set; } = [];
    public ProgressBinding? Binding { get; set; }
}

public sealed record ProgressBinding(string Kind, string ObjectId, int CatalogVersion = 1);

/// <summary>Author content only. Never contains a user's progress, hidden markers or filters.</summary>
public sealed class MapProject(MapDocument document, Dictionary<string, byte[]> assets)
{
    public MapDocument Document { get; } = document;
    public IReadOnlyDictionary<string, byte[]> Assets => assets;
    public void AddAsset(string path, byte[] bytes) => assets[path] = bytes;
    public byte[] GetAsset(string path) => assets.TryGetValue(path, out var bytes)
        ? bytes : throw new InvalidDataException($"Нет ресурса {path}.");
    public MapProject Clone() => new(Document.Clone(), new Dictionary<string, byte[]>(assets, StringComparer.Ordinal));
}

public static class MapJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 32
    };
}

public static class MarkerState
{
    public static GameObjectStatus Resolve(MapDocument map, MapMarker marker, GameStateSnapshot? snapshot)
    {
        if (marker.Binding is not { } binding || snapshot is null || snapshot.GameId != map.GameId ||
            snapshot.Availability != StatisticsAvailability.Ready || binding.CatalogVersion != snapshot.CatalogVersion)
            return GameObjectStatus.Unknown;
        return snapshot.Objects.GetValueOrDefault(new(binding.Kind, binding.ObjectId), GameObjectStatus.Unknown);
    }

    public static string Text(GameObjectStatus status) => status switch
    {
        GameObjectStatus.Completed => "Собран / выполнен",
        GameObjectStatus.Available => "Не собран / не выполнен",
        GameObjectStatus.Discovered => "Обнаружен",
        _ => "Нет актуальных данных"
    };
}
