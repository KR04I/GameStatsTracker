using System.Text.Json;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.Maps.Core;

public sealed class MapDocument
{
    public int SchemaVersion { get; set; } = 1;
    public int ContentVersion { get; set; } = 1;
    public string GameId { get; set; } = "";
    public string MapId { get; set; } = "map";
    public string Title { get; set; } = "Новая карта";
    public string BaseImage { get; set; } = "";
    public List<MapImageLayer> ImageLayers { get; set; } = [];
    public List<MapCategory> Categories { get; set; } = [];
    public List<MapMarker> Markers { get; set; } = [];
    // Developer content, never account identity, credentials or player progress.
    public List<MapAchievementGuide> AchievementGuides { get; set; } = [];
    // Missing AppID inherits the project routes. An explicit empty set disables them for that game.
    public Dictionary<int, AchievementRoutes> AchievementRoutes { get; set; } = [];
    public MapDocument Clone() => JsonSerializer.Deserialize<MapDocument>(JsonSerializer.Serialize(this, MapJson.Options), MapJson.Options)!;
}

public sealed class MapAchievementGuide
{
    public int AppId { get; set; }
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Guide { get; set; } = "";
    // Older maps inherit project tags. An explicit empty list clears them.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Tags { get; set; }
    public string? Icon { get; set; }
    public List<string> Screenshots { get; set; } = [];
    public List<string> MissionIds { get; set; } = [];
    public AchievementStatisticBinding? Statistic { get; set; }
}

public sealed class MapImageLayer
{
    public override string ToString() => Title;
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = "Изображение";
    public string Asset { get; set; } = "";
    // Coordinates relative to the original base image, not the current viewport.
    public double U { get; set; }
    public double V { get; set; }
    public double Width { get; set; } = 1;
    public double Height { get; set; } = 1;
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
    public string? Icon { get; set; }
    public MapAchievement? Achievement { get; set; }
    public ProgressBinding? Binding { get; set; }
}

public sealed record MapAchievement(int AppId, string Id, string Title)
{
    public string Description { get; init; } = "";
}

public sealed record ProgressBinding(string Kind, string ObjectId, int CatalogVersion = 1)
{
    public List<BoundMapObject>? Members { get; init; }
    public string? Title { get; init; }
}

public sealed record BoundMapObject(string Kind, string ObjectId, string Title);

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
    public static GameObjectStatus Resolve(MapDocument map, MapMarker marker, GameStateSnapshot? snapshot,
        IReadOnlyDictionary<(int AppId, string Id), bool?>? achievements = null)
    {
        // A linked Steam achievement is authoritative; never infer it from save-game progress.
        if (marker.Achievement is { } achievement)
            return achievements?.GetValueOrDefault((achievement.AppId, achievement.Id)) switch
            {
                true => GameObjectStatus.Completed,
                false => GameObjectStatus.Available,
                _ => GameObjectStatus.Unknown
            };
        if (marker.Binding is not { } binding || snapshot is null || snapshot.GameId != map.GameId ||
            snapshot.Availability != StatisticsAvailability.Ready || binding.CatalogVersion != snapshot.CatalogVersion)
            return GameObjectStatus.Unknown;
        if (binding.Members is { Count: > 0 } members)
        {
            var states = members.Select(m => snapshot.Objects.GetValueOrDefault(new(m.Kind, m.ObjectId), GameObjectStatus.Unknown)).ToArray();
            if (states.Any(s => s == GameObjectStatus.Unknown)) return GameObjectStatus.Unknown;
            return states.All(s => s == GameObjectStatus.Completed) ? GameObjectStatus.Completed : GameObjectStatus.Available;
        }
        return snapshot.Objects.GetValueOrDefault(new(binding.Kind, binding.ObjectId), GameObjectStatus.Unknown);
    }

    public static IReadOnlyList<(BoundMapObject Object, GameObjectStatus Status)> Details(MapDocument map, MapMarker marker, GameStateSnapshot? snapshot)
    {
        if (marker.Binding is not { } binding) return [];
        var members = binding.Members ?? [new(binding.Kind, binding.ObjectId, binding.Title ?? marker.Title)];
        bool ready = snapshot is not null && snapshot.GameId == map.GameId && snapshot.Availability == StatisticsAvailability.Ready &&
            snapshot.CatalogVersion == binding.CatalogVersion;
        return members.Select(m => (m, ready ? snapshot!.Objects.GetValueOrDefault(new(m.Kind, m.ObjectId), GameObjectStatus.Unknown) : GameObjectStatus.Unknown)).ToArray();
    }

    public static string Text(GameObjectStatus status) => status switch
    {
        GameObjectStatus.Completed => "Собран / выполнен",
        GameObjectStatus.Available => "Не собран / не выполнен",
        GameObjectStatus.Discovered => "Обнаружен",
        _ => "Нет актуальных данных"
    };
}
