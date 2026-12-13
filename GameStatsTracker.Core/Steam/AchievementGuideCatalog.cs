using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

public sealed record AchievementGuideDocument(int AppId, Dictionary<string, string> Achievements)
{
    public Dictionary<string, string[]> MissionLinks { get; init; } = [];
}

// Developer-authored content. Keys are stable Steam API names, not localized titles or list positions.
public sealed class AchievementGuideCatalog
{
    private readonly Dictionary<int, Dictionary<string, string>> _games = [];
    private readonly Dictionary<int, Dictionary<string, string[]>> _links = [];

    public void Load(Stream stream)
    {
        var document = JsonSerializer.Deserialize<AchievementGuideDocument>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Пустой каталог описаний достижений.");
        if (document.AppId <= 0 || document.Achievements is null ||
            document.Achievements.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is null) ||
            document.MissionLinks is null || document.MissionLinks.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is null || p.Value.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidDataException("Некорректный каталог описаний достижений.");
        _games[document.AppId] = new(document.Achievements, StringComparer.Ordinal);
        _links[document.AppId] = document.MissionLinks ?? [];
    }

    public string GetDescription(int appId, string achievementId) =>
        _games.TryGetValue(appId, out var game) && game.TryGetValue(achievementId, out var text) && !string.IsNullOrWhiteSpace(text)
            ? text : "Дополнительное руководство для этого достижения пока не добавлено. Условие получения из Steam указано выше.";

    public IReadOnlyList<string> GetAchievementsForMission(int appId, string missionId) =>
        _links.TryGetValue(appId, out var links) ? links.Where(p => p.Value.Contains(missionId, StringComparer.Ordinal)).Select(p => p.Key).ToArray() : [];
}
