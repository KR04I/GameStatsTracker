using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public sealed class BioShockProgressWindow : Window
{
    private readonly GameObjectStateStore _states;
    private IReadOnlyList<BioShockProgressEntry> _entries;
    private readonly bool _quests;
    private readonly SteamViewModel? _steam;
    private readonly StackPanel _rows = new() { Spacing = 8 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _search = new() { PlaceholderText = "Поиск по названию, описанию или локации" };
    private bool _closed;
    private readonly CheckBox _technical = new() { Content = "Полный реестр (включая вспомогательные цели и Challenge Rooms)" };

    public BioShockProgressWindow(GameObjectStateStore states, IReadOnlyList<BioShockProgressEntry> entries, bool quests, SteamViewModel? steam = null)
    {
        _steam = steam;
        if (_steam is not null) _steam.AchievementsChanged += Refresh;
        _states = states; _entries = entries; _quests = quests;
        Title = quests ? "BioShock · Задания" : "BioShock · Аудиодневники";
        Width = 950; Height = 750; MinWidth = 600; MinHeight = 400;

        var grid = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 16 };
        grid.Children.Add(_summary); Grid.SetRow(_search, 1); grid.Children.Add(_search);
        _technical.IsVisible = quests;
        Grid.SetRow(_technical, 2); grid.Children.Add(_technical);
        _technical.IsCheckedChanged += (_, _) => Refresh();
        var scroll = new ScrollViewer { Content = _rows }; Grid.SetRow(scroll, 3); grid.Children.Add(scroll); Content = grid;
        _search.TextChanged += (_, _) => Refresh();
        _states.Changed += StateChanged;
        Closed += (_, _) => { _closed = true; _states.Changed -= StateChanged; if (_steam is not null) _steam.AchievementsChanged -= Refresh; };
        Refresh();
    }

    private void StateChanged(GameStateSnapshot snapshot)
    {
        if (snapshot.GameId == BioShockGame.Id) Dispatcher.UIThread.Post(() => { if (!_closed) Refresh(); });
    }

    public void SetEntries(IReadOnlyList<BioShockProgressEntry> entries)
    {
        _entries = entries;
        Refresh();
    }

    public static (string Label, string Color) Appearance(GameObjectStatus status, bool quests) => status switch
    {
        GameObjectStatus.Completed => (quests ? "✓ Выполнено" : "✓ Подобран", "#45C987"),
        GameObjectStatus.Discovered when quests => ("● Текущее задание", "#F4CD55"),
        GameObjectStatus.Available => (quests ? "Не активно" : "Не подобран", "#939DAA"),
        _ => ("? Нет данных", "#939DAA")
    };

    private void Refresh()
    {
        var snapshot = _states.Get(BioShockGame.Id);
        GameObjectStatus State(BioShockProgressEntry entry) => snapshot?.Availability == StatisticsAvailability.Ready && snapshot.CatalogVersion == 1
            ? snapshot.Objects.GetValueOrDefault(new(_quests ? "quest" : "audio-diary", entry.Id), GameObjectStatus.Unknown)
            : GameObjectStatus.Unknown;
        // Visibility and progress are independent. Never infer HUD membership
        // from completion, ActiveQuest, ID spelling, or previous snapshots.
        var entries = _entries.Where(e => !_quests || _technical.IsChecked == true ||
            (snapshot?.Availability == StatisticsAvailability.Ready && snapshot.CatalogVersion == 1 &&
             snapshot.Objects.GetValueOrDefault(new("quest-visible", e.Id)) == GameObjectStatus.Discovered)).ToArray();
        int known = entries.Count(e => State(e) != GameObjectStatus.Unknown);
        int completed = entries.Count(e => State(e) == GameObjectStatus.Completed);
        _summary.Text = $"{(_quests ? "Задания" : "Аудиодневники")}: {entries.Length} · {(_quests ? "выполнено" : "подобрано")}: {(known == entries.Length && known > 0 ? completed.ToString() : "—")}\n" +
            (_quests ? "Зелёный — выполнено по флагу игры; жёлтый — активное; серый — не активно. Список раскрывает сюжет.\nПорядок: начало → финал; затем дополнительные цели и Challenge Rooms. Параллельные цели можно проходить в другом порядке.\nИгра может завершить цель при сюжетной замене, без достижения её первоначальной задачи.\n" : "Зелёный — подобран; серый — не подобран.\n") +
            (known < entries.Length ? "Для части записей нет подтверждённого состояния: «Нет данных» не означает отсутствие прогресса.\n" : "") + snapshot?.Source;
        string query = _search.Text?.Trim() ?? "";
        _rows.Children.Clear();
        foreach (var entry in entries.Where(e => (e.Title + " " + e.Description + " " + e.Location).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            GameStatsTracker.Core.TrackerLanguage.Text(e.Title ?? "", false).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            GameStatsTracker.Core.TrackerLanguage.Text(e.Description ?? "", false).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            GameStatsTracker.Core.TrackerLanguage.Text(e.Location ?? "", false).Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var appearance = Appearance(State(entry), _quests);
            var statusClass = State(entry) switch
            {
                GameObjectStatus.Completed => "questCompleted",
                GameObjectStatus.Discovered when _quests => "questActive",
                _ => "questInactive"
            };
            var content = new StackPanel { Spacing = 5 };
            content.Children.Add(new TextBlock { Text = entry.Title, FontSize = 18, Classes = { statusClass }, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = $"{entry.Location} · {appearance.Label}", Classes = { statusClass }, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(entry.Description)) content.Children.Add(new TextBlock { Text = entry.Description, TextWrapping = TextWrapping.Wrap });
            if (_quests && _steam is not null)
                content.Children.Add(MissionAchievementsPanel.Create(_steam.GetMissionAchievements(entry.Id),
                    achievement =>
                    {
                        var detail = new AchievementDetailsWindow { DataContext = achievement }; detail.Follow(_steam);
                        GameStatsTracker.SDK.GameNavigation.ShowDetails(this, detail);
                    }));
            _rows.Children.Add(new Border { Padding = new Thickness(14), CornerRadius = new CornerRadius(6), Classes = { "surface" }, Child = content });
        }
    }
}
