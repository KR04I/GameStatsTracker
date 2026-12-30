using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameStatsTracker.Core.Steam;

// Ordered developer content. A step references a Steam API name, never a copy of its guide or unlock state.
public sealed class AchievementRoutes
{
    public string? DefaultId { get; set; }
    public List<AchievementRoute> Items { get; set; } = [];
    public AchievementRoutes Clone() => JsonSerializer.Deserialize<AchievementRoutes>(JsonSerializer.SerializeToUtf8Bytes(this))!;

    // Preserve legacy overrides only while they still describe the exact same source text.
    public void RetainMatchingTranslations(AchievementRoutes original)
    {
        foreach (var route in Items)
        {
            var prior = original.Items.Find(r => r.Id == route.Id);
            route.TitleEn = prior?.Title == route.Title ? prior?.TitleEn : null;
            // A step may have been moved. Only carry its translation across stages if the match is unambiguous.
            var moved = prior?.Stages.SelectMany(s => s.Entries).Where(e => e.Note is not null && e.NoteEn is not null)
                .GroupBy(e => (e.Id.ToUpperInvariant(), e.Note!))
                .ToDictionary(g => g.Key, g => g.Select(e => e.NoteEn).Distinct().Take(2).ToArray());
            foreach (var stage in route.Stages)
            {
                var old = prior?.Stages.Find(s => s.Id == stage.Id);
                stage.TitleEn = old?.Title == stage.Title ? old?.TitleEn : null;
                var steps = old?.Entries.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
                foreach (var step in stage.Entries)
                {
                    var previous = steps?.GetValueOrDefault(step.Id);
                    step.NoteEn = previous?.Note == step.Note ? previous?.NoteEn :
                        step.Note is not null && moved?.GetValueOrDefault((step.Id.ToUpperInvariant(), step.Note)) is [var match] ? match : null;
                }
            }
        }
    }

    public void Validate()
    {
        if (Items is null || Items.Count > 40) throw new InvalidDataException("Допускается до 40 маршрутов для одной игры.");
        var routes = new HashSet<string>(StringComparer.Ordinal);
        int total = 0;
        foreach (var route in Items)
        {
            if (route is null || !ValidKey(route.Id) || !routes.Add(route.Id) || !ValidTitle(route.Title, route.TitleEn) ||
                route.Stages is null || route.Stages.Count is < 1 or > 500)
                throw new InvalidDataException("Проверьте название, уникальный ID и этапы маршрута (от 1 до 500).");
            var stages = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stage in route.Stages)
            {
                if (stage is null || !ValidKey(stage.Id) || !stages.Add(stage.Id) || !ValidTitle(stage.Title, stage.TitleEn) ||
                    stage.Entries is null || stage.Entries.Count > 5000 || (total += stage.Entries.Count) > 25000)
                    throw new InvalidDataException($"{route.Title}: проверьте названия и ID этапов. Лимит — 5000 достижений на этап и 25 000 привязок на игру.");
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in stage.Entries)
                {
                    if (entry is null || !ValidText(entry.Id, 160) || !ids.Add(entry.Id) || !RouteEntry.Actions.Contains(entry.Action) ||
                        !OptionalText(entry.Note, 2000) || !OptionalText(entry.NoteEn, 2000) ||
                        entry.MissionId is not null && !ValidText(entry.MissionId, 160))
                        throw new InvalidDataException($"{stage.Title}: проверьте ID, действие, пояснения и задание. Достижение нельзя повторять в одном этапе.");
                }
            }
        }
        if (DefaultId is not null && !routes.Contains(DefaultId)) throw new InvalidDataException("Не найден маршрут по умолчанию.");
    }

    private static bool ValidKey(string id) => ValidText(id, 80) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static bool ValidTitle(string value, string? en) => ValidText(value, 160) && OptionalText(en, 160);
    private static bool ValidText(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);
    private static bool OptionalText(string? value, int max) => value is null || value.Length <= max && !value.Contains('\0');
    public static string Localize(string? ru, string? en, bool english) => english && !string.IsNullOrWhiteSpace(en) ? en : TrackerLanguage.Text(ru ?? "");
}

public sealed class AchievementRoute
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TitleEn { get; set; }
    public List<RouteStage> Stages { get; set; } = [];
}

public sealed class RouteStage
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TitleEn { get; set; }
    public List<RouteEntry> Entries { get; set; } = [];
}

public sealed class RouteEntry
{
    public string Id { get; set; } = "";
    public string Action { get; set; } = "obtain";
    public string? Note { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NoteEn { get; set; }
    public string? MissionId { get; set; }
    public static IReadOnlyList<string> Actions { get; } = ["obtain", "start", "continue", "finish", "last_chance", "anytime"];
    public static string Label(string action, bool english = false) => action switch
    {
        "start" => english ? "Start" : "Начать",
        "continue" => english ? "Continue" : "Продолжить",
        "finish" => english ? "Finish" : "Завершить",
        "last_chance" => english ? "Last chance" : "Последняя возможность",
        "anytime" => english ? "Any time" : "В любое время",
        _ => english ? "Unlock" : "Получить"
    };
}
