using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

public sealed record AchievementStatisticBinding(string StatisticId, decimal Target);

public sealed record AchievementGuideDocument(int AppId, Dictionary<string, string> Achievements)
{
    public Dictionary<string, string[]> MissionLinks { get; init; } = [];
    public Dictionary<string, AchievementStatisticBinding> StatisticLinks { get; init; } = [];
}

// Developer-authored content. Keys are stable Steam API names, not localized titles or list positions.
public sealed class AchievementGuideCatalog
{
    private readonly Dictionary<int, Dictionary<string, string>> _games = [];
    private readonly Dictionary<int, Dictionary<string, string[]>> _links = [];
    private readonly Dictionary<int, Dictionary<string, AchievementStatisticBinding>> _statistics = [];

    public static void ValidateStatistics(AchievementGuideDocument document)
    {
        if (document.StatisticLinks is null || document.StatisticLinks.Any(p =>
            string.IsNullOrWhiteSpace(p.Key) || p.Value is null || string.IsNullOrWhiteSpace(p.Value.StatisticId) || p.Value.Target <= 0))
            throw new InvalidDataException("Некорректная привязка статистики достижения: укажите счётчик и положительную цель.");
    }

    public AchievementStatisticBinding? GetStatisticBinding(int appId, string achievementId) =>
        _statistics.TryGetValue(appId, out var bindings) ? bindings.GetValueOrDefault(achievementId) : null;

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
        _statistics[document.AppId] = new(document.StatisticLinks, StringComparer.Ordinal);
        _games[document.AppId] = new(document.Achievements, StringComparer.Ordinal);
        _links[document.AppId] = document.MissionLinks ?? [];
    }

    public string GetDescription(int appId, string achievementId) =>
        _games.TryGetValue(appId, out var game) && game.TryGetValue(achievementId, out var text) && !string.IsNullOrWhiteSpace(text)
            ? text : "Дополнительное руководство для этого достижения пока не добавлено. Условие получения из Steam указано выше.";

    public IReadOnlyList<string> GetAchievementsForMission(int appId, string missionId) =>
        _links.TryGetValue(appId, out var links) ? links.Where(p => p.Value.Contains(missionId, StringComparer.Ordinal)).Select(p => p.Key).ToArray() : [];
}
