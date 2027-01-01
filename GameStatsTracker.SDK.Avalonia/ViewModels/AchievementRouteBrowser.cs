using System;
using System.Collections.Generic;
using System.Linq;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Core;

namespace GameStatsTracker.Desktop.ViewModels;

public enum AchievementOrder { Original, Recommended, Date, Title, Progress, Missable, Locked, Rarity }

public sealed record RouteHeader(string Id, string Title, string Count, double Percent, bool Known, bool Collapsed)
{
    public string Arrow => Collapsed ? "▶" : "▼";
}

public sealed record RouteObjective(string Title, string TitleEn, int? Done, int Total)
{
    public string Describe(bool english) => $"{(english ? TitleEn : Title)} {Done?.ToString() ?? "—"}/{Total}";
}

// Local progress belongs to one step of a route in the current save, independent of Steam.
public sealed record RouteProgress(string Route, string Stage, string Achievement, int? Done, int Total)
{
    public IReadOnlyList<RouteObjective> Objectives { get; init; } = [];
    // This goal is displayed once in the details, independently of stage completion.
    public RouteObjective? SharedGoal { get; init; }
    public string Describe(bool english) => Objectives.Count == 0 ? Counter :
        string.Join(" · ", Objectives.Select(o => o.Describe(english)));

    // The game publishes fresh collections on each poll. Avoid rebuilding the list on identical readings.
    internal bool SameProgress(RouteProgress other) =>
        this with { Objectives = other.Objectives } == other && Objectives.SequenceEqual(other.Objectives);

    public bool? Completed => Done.HasValue ? Done == Total : null;
    public string Counter => $"{Done?.ToString() ?? "—"}/{Total}";
    public double Percent => Done.HasValue && Total > 0 ? Done.Value * 100d / Total : 0;
}

public sealed record RouteRow(SteamAchievementViewModel Achievement, RouteHeader Header, RouteEntry? Entry, bool English,
    string? MissionTitle, RouteProgress? Local = null)
{
    public string ActionText => Entry is null ? "" : RouteEntry.Label(Entry.Action, English) +
        (MissionTitle is { Length: > 0 } ? (English ? " · Before: " : " · До задания: ") + TrackerLanguage.Text(MissionTitle) : "");
    public string Note => AchievementRoutes.Localize(Entry?.Note, Entry?.NoteEn, English);
    public bool HasNote => Note.Length != 0;
    public bool Bound => Entry is not null;
    public bool HasLocal => Local != null;
    public bool ShowWarning => Entry?.Action == "last_chance" || Achievement.IsMissable;
    public string Warning => MissionTitle is { Length: > 0 } ? (English ? "Before: " : "До задания: ") + TrackerLanguage.Text(MissionTitle)
        : Entry?.Action == "last_chance" ? RouteEntry.Label("last_chance", English) : English ? "Missable" : "Пропускаемое";
    public bool Completed => Local is null ? Achievement.ListCompleted : Local.Completed == true;
    public string Symbol => Local is null ? Achievement.ListSymbol : Local.Completed switch { true => "✓", false => "○", _ => "—" };
    public string Summary => Local is null ? Achievement.ListStatus : (English ? "Stage: " : "Этап: ") + Local.Describe(English);
}

// Only the presentation is repeated. All occurrences point at the original live Steam row.
public static class AchievementRouteBrowser
{
    public static object[] Build(IReadOnlyList<SteamAchievementViewModel> source, AchievementRoute? group,
        AchievementRoute? recommended, AchievementOrder order, IReadOnlySet<string> collapsed, bool english,
        IReadOnlyDictionary<string, double>? rarity = null, IReadOnlyDictionary<string, string>? missions = null,
        IReadOnlyList<RouteProgress>? progress = null)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var indexed = source.Select((row, index) => (row, index)).ToDictionary(x => x.row.Definition.Id, comparer);
        var ranks = new Dictionary<string, int>(comparer);
        var urgent = new HashSet<string>(comparer);
        if (group is null && recommended is not null)
        {
            // In a flat list prefer the actual unlock point to preparatory steps.
            var steps = recommended.Stages.SelectMany(s => s.Entries).ToArray();
            for (int i = 0; i < steps.Length; i++)
            {
                var e = steps[i];
                if (e.Action == "last_chance") urgent.Add(e.Id);
                if (e.Action is not ("start" or "continue")) ranks.TryAdd(e.Id, i);
            }
            for (int i = 0; i < steps.Length; i++) ranks.TryAdd(steps[i].Id, i);
        }
        IEnumerable<T> Sort<T>(IEnumerable<T> values, Func<T, SteamAchievementViewModel> row, Func<T, bool> warning)
        {
            string Id(T x) => row(x).Definition.Id;
            return order switch
            {
                AchievementOrder.Original => values.OrderBy(x => indexed[Id(x)].index),
                AchievementOrder.Recommended when group is null => values.OrderBy(x => ranks.GetValueOrDefault(Id(x), int.MaxValue)),
                AchievementOrder.Date => values.OrderByDescending(x => row(x).Definition.IsUnlocked == true ? row(x).Definition.UnlockedAt : null),
                AchievementOrder.Title => values.OrderBy(x => TrackerLanguage.Text(row(x).Definition.Title, false), StringComparer.CurrentCultureIgnoreCase),
                AchievementOrder.Progress => values.OrderByDescending(x => row(x).HasKnownProgress ? row(x).StatisticPercent : -1),
                AchievementOrder.Missable => values.OrderByDescending(x => warning(x) || row(x).Tags.Contains("missable")),
                AchievementOrder.Locked => values.OrderBy(x => row(x).Definition.IsUnlocked switch { false => 0, null => 1, true => 2 }),
                AchievementOrder.Rarity when rarity is not null => values.OrderBy(x => rarity.GetValueOrDefault(Id(x), double.MaxValue)),
                _ => values
            };
        }
        if (group is null) return Sort(source, row => row, row => urgent.Contains(row.Definition.Id)).Cast<object>().ToArray();
        var result = new List<object>();
        var assigned = new HashSet<string>(comparer);
        void Add(string key, string label, List<(SteamAchievementViewModel Row, RouteEntry? Entry)> items)
        {
            if (items.Count == 0) return;
            RouteProgress? Local(SteamAchievementViewModel row) => progress?.FirstOrDefault(p => p.Route == group.Id && p.Stage == key &&
                comparer.Equals(p.Achievement, row.Definition.Id));
            bool? Complete(SteamAchievementViewModel row) => Local(row) is { } local ? local.Completed : row.ConfirmedUnlock;
            int done = items.Count(x => Complete(x.Row) == true);
            bool known = items.All(x => Complete(x.Row).HasValue);
            string count = known ? $"{done}/{items.Count}" : done > 0 ? $"{done}+/{items.Count}" : $"—/{items.Count}";
            var header = new RouteHeader(key, label, count, 100d * done / items.Count, known, collapsed.Contains(key));
            result.Add(header);
            if (header.Collapsed) return;
            var sorted = Sort(items, x => x.Row, x => x.Entry?.Action == "last_chance");
            if (order == AchievementOrder.Progress)
                sorted = items.OrderByDescending(x => Local(x.Row) is { } local ? local.Done.HasValue ? local.Percent : -1 :
                    x.Row.HasKnownProgress ? x.Row.StatisticPercent : -1);
            result.AddRange(sorted.Select(x => new RouteRow(x.Row, header, x.Entry, english,
                x.Entry?.MissionId is { } id ? missions?.GetValueOrDefault(id) : null, Local(x.Row))));
        }
        for (int i = 0; i < group.Stages.Count; i++)
        {
            var stage = group.Stages[i];
            var items = new List<(SteamAchievementViewModel, RouteEntry?)>();
            foreach (var entry in stage.Entries)
                if (indexed.TryGetValue(entry.Id, out var match))
                {
                    assigned.Add(entry.Id);
                    items.Add((match.row, entry));
                }
            Add(stage.Id, $"{i + 1:00}. {AchievementRoutes.Localize(stage.Title, stage.TitleEn, english)}", items);
        }
        Add("", english ? "Unassigned" : "Без привязки", source.Where(r => !assigned.Contains(r.Definition.Id))
            .Select(r => (r, (RouteEntry?)null)).ToList());
        return result.ToArray();
    }
}
