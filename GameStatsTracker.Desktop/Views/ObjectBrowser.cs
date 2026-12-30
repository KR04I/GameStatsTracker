using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

/// <summary>A shared, searchable view of the active project's relationships, including incoming links.</summary>
public sealed class ObjectBrowser : UserControl
{
    private readonly GameProject _project;
    private readonly SteamViewModel _steam;
    private readonly Dictionary<string, GameObjectDefinition> _objects;
    private readonly TextBox _search = new() { PlaceholderText = "Название, тип или ID" };
    private readonly ListBox _list = new();
    private readonly StackPanel _details = new() { Spacing = 8 };
    private readonly TextBlock _status = new() { Foreground = Brushes.LightGreen };
    private readonly Expander _panel = new() { Header = "Объекты и связи", Foreground = Brushes.White };
    private GameObjectDefinition? _selected;
    private GameStateSnapshot? _snapshot;
    private IReadOnlyDictionary<string, bool?>? _unlocks;

    public ObjectBrowser(GameProject project, SteamViewModel steam)
    {
        _project = project;
        _steam = steam;
        _objects = project.Catalog.Objects.ToDictionary(GameProject.Key);
        var grid = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,*"), ColumnSpacing = 14, RowSpacing = 8, Height = 320 };
        grid.Children.Add(_search);
        Grid.SetRow(_list, 1);
        grid.Children.Add(_list);
        var scroll = new ScrollViewer { Content = _details };
        Grid.SetColumn(scroll, 1);
        Grid.SetRowSpan(scroll, 2);
        grid.Children.Add(scroll);
        _panel.Content = grid;
        Content = _panel;
        _search.TextChanged += (_, _) => { if (_lastSearch != _search.Text) Filter(); };
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is Entry entry) Select(entry.Item);
        };
        _panel.PropertyChanged += (_, change) =>
        {
            if (change.Property != Expander.IsExpandedProperty || !_panel.IsExpanded) return;
            if (_list.ItemsSource is null) Filter(); else RefreshStatus();
        };
    }

    private sealed record Entry(GameObjectDefinition Item)
    {
        public override string ToString() => Item.Title + " · " + GameProject.Key(Item);
    }

    private string? _lastSearch;
    private void Filter()
    {
        _lastSearch = _search.Text;
        var items = _objects.Values.Where(o => (o.Title + " " + Core.TrackerLanguage.Text(o.Title, false) + " " + GameProject.Key(o))
            .Contains(_search.Text ?? "", StringComparison.OrdinalIgnoreCase)).Select(o => new Entry(o)).ToArray();
        _list.ItemsSource = items;
        if (items.Length > 0) _list.SelectedIndex = 0;
        else { _selected = null; _details.Children.Clear(); }
    }

    private void Select(GameObjectDefinition item)
    {
        _selected = item;
        _details.Children.Clear();
        void AddText(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                _details.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        }
        AddText(item.Title);
        _details.Children.Add(_status);
        RefreshStatus();
        AddText(item.Description);
        if (item.Kind == "achievement") AddText(_steam.GetAchievement(item.ObjectId).Guide);
        if (item.Fields is not null) foreach (var field in item.Fields) AddText(field.Key + ": " + field.Value);
        void Link(string label, string key)
        {
            var other = _objects[key];
            var link = new Button { Content = label + " · " + other.Title };
            link.Click += (_, _) =>
            {
                _search.Text = "";
                Filter();
                _list.SelectedItem = _list.Items.Cast<Entry>().First(e => e.Item == other);
                _list.ScrollIntoView(_list.SelectedIndex);
            };
            _details.Children.Add(link);
        }
        string key = GameProject.Key(item);
        foreach (var edge in _project.Relationships)
        {
            if (edge.Source == key) Link(edge.Type + " →", edge.Target);
            else if (edge.Target == key) Link(edge.Type + " ←", edge.Source);
        }
        foreach (var member in item.Members ?? []) Link("В составе", GameProject.Key(member));
    }

    internal void Update(GameStateSnapshot? snapshot, IReadOnlyDictionary<string, bool?> unlocks)
    {
        _snapshot = snapshot;
        _unlocks = unlocks;
        if (_panel.IsExpanded) RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_selected is not { } item) return;
        if (item.Kind == "statistic" && _snapshot is { Availability: StatisticsAvailability.Ready } state &&
            state.GameId == _project.GameId && state.CatalogVersion == _project.Catalog.Version)
            _status.Text = state.Statistics.GetValueOrDefault(item.ObjectId)?.ToString("0.##") ?? "Нет данных";
        else _status.Text = MarkerState.Text(_project.Resolve(item, _snapshot, _unlocks));
    }
}
