using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Games.BioShock;

namespace GameStatsTracker.Desktop.Views;

public sealed class BioShockProgressWindow : Window
{
    private readonly GameObjectStateStore _states;
    private readonly IReadOnlyList<BioShockProgressEntry> _entries;
    private readonly bool _quests;
    private readonly StackPanel _rows = new() { Spacing = 8 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
    private readonly TextBox _search = new() { PlaceholderText = "Поиск по названию, описанию или локации" };
    private bool _closed;

    public BioShockProgressWindow(GameObjectStateStore states, IReadOnlyList<BioShockProgressEntry> entries, bool quests)
    {
        _states = states; _entries = entries; _quests = quests;
        Title = quests ? "BioShock · Задания" : "BioShock · Аудиодневники";
        Width = 950; Height = 750; MinWidth = 600; MinHeight = 400;
        Background = new SolidColorBrush(Color.Parse("#101216"));
        var grid = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,Auto,*"), RowSpacing = 16 };
        grid.Children.Add(_summary); Grid.SetRow(_search, 1); grid.Children.Add(_search);
        var scroll = new ScrollViewer { Content = _rows }; Grid.SetRow(scroll, 2); grid.Children.Add(scroll); Content = grid;
        _search.TextChanged += (_, _) => Refresh();
        _states.Changed += StateChanged;
        Closed += (_, _) => { _closed = true; _states.Changed -= StateChanged; };
        Refresh();
    }

    private void StateChanged(GameStateSnapshot snapshot)
    {
        if (snapshot.GameId == BioShockGame.Id) Dispatcher.UIThread.Post(() => { if (!_closed) Refresh(); });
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
        int known = _entries.Count(e => State(e) != GameObjectStatus.Unknown);
        int completed = _entries.Count(e => State(e) == GameObjectStatus.Completed);
        _summary.Text = $"{(_quests ? "Задания" : "Аудиодневники")}: {_entries.Count} · {(_quests ? "выполнено" : "подобрано")}: {(known == _entries.Count && known > 0 ? completed.ToString() : "—")}\n" +
            (_quests ? "Зелёный — выполнено по флагу игры; жёлтый — активное; серый — не активно. Список раскрывает сюжет.\nИгра может завершить цель при сюжетной замене, без достижения её первоначальной задачи.\n" : "Зелёный — подобран; серый — не подобран.\n") +
            (known < _entries.Count ? "Для части записей нет подтверждённого состояния: «Нет данных» не означает отсутствие прогресса.\n" : "") + snapshot?.Source;
        string query = _search.Text?.Trim() ?? "";
        _rows.Children.Clear();
        foreach (var entry in _entries.Where(e => (e.Title + " " + e.Description + " " + e.Location).Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var appearance = Appearance(State(entry), _quests);
            var brush = new SolidColorBrush(Color.Parse(appearance.Color));
            var content = new StackPanel { Spacing = 5 };
            content.Children.Add(new TextBlock { Text = entry.Title, FontSize = 18, Foreground = brush, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = $"{entry.Location} · {appearance.Label}", Foreground = brush, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(entry.Description)) content.Children.Add(new TextBlock { Text = entry.Description, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
            _rows.Children.Add(new Border { Padding = new Thickness(14), CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.Parse("#1B2028")), Child = content });
        }
    }
}
