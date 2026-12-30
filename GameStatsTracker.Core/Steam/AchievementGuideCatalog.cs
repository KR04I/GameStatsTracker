using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

public sealed record AchievementStatisticBinding(string StatisticId, decimal Target);

public sealed record AchievementGuideDocument(int AppId, Dictionary<string, string> Achievements)
{
    public Dictionary<string, string[]> MissionLinks { get; init; } = [];
    public Dictionary<string, AchievementStatisticBinding> StatisticLinks { get; init; } = [];
    public Dictionary<string, SteamAchievement> Definitions { get; init; } = [];
    public Dictionary<string, string[]> Screenshots { get; init; } = [];
    public Dictionary<string, string[]> Tags { get; init; } = [];
    public AchievementRoutes Routes { get; init; } = new();
}

// Developer-authored content. Keys are stable Steam API names, not localized titles or list positions.
public sealed class AchievementGuideCatalog
{
    public const string EmptyGuide = "Дополнительное руководство для этого достижения пока не добавлено. Условие получения из Steam указано выше.";
    private readonly Dictionary<int, Dictionary<string, string>> _games = [];
    private readonly Dictionary<int, Dictionary<string, string[]>> _links = [];
    private readonly Dictionary<int, Dictionary<string, AchievementStatisticBinding>> _statistics = [];
    private readonly Dictionary<int, AchievementGuideDocument> _documents = [];

    public static bool IsScreenshotPath(string path) => path is { Length: < 180 } &&
        path.StartsWith("images/", StringComparison.Ordinal) && path.Split('/').Length == 2 &&
        path[7..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static void ValidateMedia(AchievementGuideDocument document)
    {
        if (document.Screenshots is null || document.Definitions is null || document.Screenshots.Any(p =>
            string.IsNullOrWhiteSpace(p.Key) || p.Value is null || p.Value.Length > 20 || p.Value.Any(s => s is null || !IsScreenshotPath(s))))
            throw new InvalidDataException("Некорректные скриншоты руководства.");
        if (document.Definitions.Any(p => p.Value is null || p.Key != p.Value.Id || string.IsNullOrWhiteSpace(p.Key) ||
            p.Value.IsUnlocked is not null || p.Value.UnlockedAt is not null))
            throw new InvalidDataException("Каталог разработчика не должен содержать личный прогресс Steam.");
    }

    private static T? Find<T>(IReadOnlyDictionary<string, T>? values, string id)
    {
        if (values is null) return default;
        if (values.TryGetValue(id, out var exact)) return exact;
        return values.FirstOrDefault(p => string.Equals(p.Key, id, StringComparison.OrdinalIgnoreCase)).Value;
    }

    public SteamAchievement? GetDefinition(int appId, string id) => Find(_documents.GetValueOrDefault(appId)?.Definitions, id);
    public AchievementRoutes GetRoutes(int appId) => _documents.GetValueOrDefault(appId)?.Routes ?? new();
    public IReadOnlyList<string> GetTags(int appId, string id) => Find(_documents.GetValueOrDefault(appId)?.Tags, id) ?? [];
    public IEnumerable<string> GetAchievementIds(int appId) => _documents.TryGetValue(appId, out var doc)
        ? doc.Definitions.Keys.Concat(doc.Achievements.Keys).Concat(doc.Tags.Keys).Distinct(StringComparer.OrdinalIgnoreCase) : [];

    public static void ValidateTags(AchievementGuideDocument document)
    {
        if (document.Tags is null || document.Tags.Any(p => string.IsNullOrWhiteSpace(p.Key) || !AchievementTag.AreValid(p.Value)) ||
            document.Tags.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Tags.Count)
            throw new InvalidDataException("Некорректные или повторяющиеся теги достижений.");
    }
    public IReadOnlyList<string> GetScreenshots(int appId, string id) => Find(_documents.GetValueOrDefault(appId)?.Screenshots, id) ?? [];

    public static void ValidateStatistics(AchievementGuideDocument document)
    {
        if (document.StatisticLinks is null || document.StatisticLinks.Any(p =>
            string.IsNullOrWhiteSpace(p.Key) || p.Value is null || string.IsNullOrWhiteSpace(p.Value.StatisticId) || p.Value.Target <= 0))
            throw new InvalidDataException("Некорректная привязка статистики достижения: укажите счётчик и положительную цель.");
    }

    public AchievementStatisticBinding? GetStatisticBinding(int appId, string achievementId) =>
        Find(_statistics.GetValueOrDefault(appId), achievementId);

    public void Load(Stream stream)
    {
        var document = JsonSerializer.Deserialize<AchievementGuideDocument>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Пустой каталог описаний достижений.");
        if (document.AppId <= 0 || document.Achievements is null ||
            document.Achievements.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is null) ||
            document.MissionLinks is null || document.MissionLinks.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is null || p.Value.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidDataException("Некорректный каталог описаний достижений.");
        ValidateStatistics(document);
        ValidateMedia(document);
        ValidateTags(document);
        (document.Routes ?? throw new InvalidDataException("Некорректные маршруты достижений.")).Validate();
        _documents[document.AppId] = document;
        _statistics[document.AppId] = new(document.StatisticLinks, StringComparer.Ordinal);
        _games[document.AppId] = new(document.Achievements, StringComparer.Ordinal);
        _links[document.AppId] = document.MissionLinks ?? [];
    }

    public string GetDescription(int appId, string achievementId) =>
        Find(_games.GetValueOrDefault(appId), achievementId) is { } text && !string.IsNullOrWhiteSpace(text)
            ? text : EmptyGuide;

    public IReadOnlyList<string> GetAchievementsForMission(int appId, string missionId) =>
        _links.TryGetValue(appId, out var links) ? links.Where(p => p.Value.Contains(missionId, StringComparer.Ordinal)).Select(p => p.Key).ToArray() : [];
}
