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

public sealed record RouteRow(SteamAchievementViewModel Achievement, RouteHeader Header, RouteEntry? Entry, bool English, string? MissionTitle)
{
    public string Accent => Entry?.Action == "last_chance" ? "#FFDB4D" : "#9FC9FF";
    public string ActionText => Entry is null ? "" : RouteEntry.Label(Entry.Action, English) +
        (Entry.MissionId is { } mission ? (English ? " · Before: " : " · До задания: ") + TrackerLanguage.Text(MissionTitle ?? mission) : "");
    public string Note => AchievementRoutes.Localize(Entry?.Note, Entry?.NoteEn, English);
    public bool HasNote => Note.Length != 0;
    public bool Bound => Entry is not null;
}

// Only the presentation is repeated. All occurrences point at the original live Steam row.
public static class AchievementRouteBrowser
{
    public static object[] Build(IReadOnlyList<SteamAchievementViewModel> source, AchievementRoute? group,
        AchievementRoute? recommended, AchievementOrder order, IReadOnlySet<string> collapsed, bool english,
        IReadOnlyDictionary<string, double>? rarity = null, IReadOnlyDictionary<string, string>? missions = null)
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
            int done = items.Count(x => x.Row.ConfirmedUnlock == true);
            bool known = items.All(x => x.Row.ConfirmedUnlock.HasValue);
            var header = new RouteHeader(key, label, known ? $"{done}/{items.Count}" : $"—/{items.Count}",
                100d * done / items.Count, known, collapsed.Contains(key));
            result.Add(header);
            if (!header.Collapsed)
                result.AddRange(Sort(items, x => x.Row, x => x.Entry?.Action == "last_chance")
                    .Select(x => new RouteRow(x.Row, header, x.Entry, english,
                        x.Entry?.MissionId is { } id ? missions?.GetValueOrDefault(id) : null)));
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
