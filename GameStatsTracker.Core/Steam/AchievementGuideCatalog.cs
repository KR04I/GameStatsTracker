using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

public sealed record AchievementGuideDocument(int AppId, Dictionary<string, string> Achievements);

// Developer-authored content. Keys are stable Steam API names, not localized titles or list positions.
public sealed class AchievementGuideCatalog
{
    private readonly Dictionary<int, Dictionary<string, string>> _games = [];

    public void Load(Stream stream)
    {
        var document = JsonSerializer.Deserialize<AchievementGuideDocument>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Пустой каталог описаний достижений.");
        if (document.AppId <= 0 || document.Achievements is null ||
            document.Achievements.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is null))
            throw new InvalidDataException("Некорректный каталог описаний достижений.");
        _games[document.AppId] = new(document.Achievements, StringComparer.Ordinal);
    }

    public string GetDescription(int appId, string achievementId) =>
        _games.TryGetValue(appId, out var game) && game.TryGetValue(achievementId, out var text) && !string.IsNullOrWhiteSpace(text)
            ? text : "Дополнительное руководство для этого достижения пока не добавлено. Условие получения из Steam указано выше.";
}
