namespace GameStatsTracker.Core.Steam;

// Only stable IDs go into packages. The editor and reader share the display names.
public sealed record AchievementTag(string Id, string Title)
{
    public static IReadOnlyList<AchievementTag> All { get; } =
    [
        new("story", "Сюжетное"), new("missable", "Пропускаемое"), new("online", "Онлайн"),
        new("coop", "Кооператив"), new("multiplayer", "Мультиплеер"), new("dlc", "DLC"),
        new("grind", "Гринд"), new("collectible", "Коллекционное"), new("buggy", "Проблемное"),
        new("rng", "Случайное"), new("challenge", "Испытание"), new("difficulty", "Сложность"),
        new("multiple_runs", "Несколько прохождений"), new("ng_plus", "Новая игра+"),
        new("timed", "На время"), new("hidden", "Скрытое"), new("unobtainable", "Недоступное"),
        new("completion", "На 100%")
    ];

    private static readonly Dictionary<string, string> Titles = All.ToDictionary(t => t.Id, t => t.Title, StringComparer.Ordinal);
    public static string Label(string id) => Titles.GetValueOrDefault(id, id);

    public static bool AreValid(IReadOnlyCollection<string>? ids) => ids is not null && ids.Count <= All.Count &&
        ids.All(id => id is not null && Titles.ContainsKey(id)) && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count;
}
