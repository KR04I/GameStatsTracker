using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Maps.Avalonia;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

/// <summary>Consumer of developer-shipped maps; only visibility preferences are user-editable.</summary>
public sealed class InteractiveMapWindow : Window
{
    private readonly GameObjectStateStore _states;
    private readonly SteamViewModel? _steam;
    private readonly string _gameId;
    private readonly BundledMapCatalog _library;
    private readonly MapPreferenceRepository _repository;
    private readonly MapView _map = new();
    private readonly ComboBox _maps = new() { MinWidth = 240 };
    private readonly StackPanel _categories = new() { Spacing = 6 };
    private readonly TextBlock _status = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _message = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _progress = new() { FontSize = 21 };
    private readonly TextBlock _empty = new()
    {
        Text = "Для данной игры отсутствует интерактивная карта",
        FontSize = 24, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(32), Name = "MissingMapMessage"
    };
    private readonly StackPanel _toolbar;
    private readonly Grid _sidebar;
    private readonly TextBox _search = new() { PlaceholderText = "Поиск маркера" };
    private readonly ListBox _markers = new();
    private readonly CheckBox _hideCompleted = new() { Content = "Скрывать выполненные" };
    private readonly Dictionary<string, MarkerDetailsWindow> _cards = [];
    private readonly Dictionary<string, AchievementDetailsWindow> _achievementCards = [];
    private MapProject? _project;
    private MapPreferences _preferences = new();
    private IReadOnlyList<InstalledMap> _installed = [];
    private bool _closed;
    private bool _switching;
    private string? _listSignature;

    public InteractiveMapWindow(GameObjectStateStore states, string gameId, string? dataDirectory = null, string? applicationDirectory = null, SteamViewModel? steam = null)
    {
        _steam = steam;
        if (_steam is not null) _steam.AchievementsChanged += UpdateAchievementCards;
        _states = states; _gameId = gameId;
        string root = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker");
        _library = new(applicationDirectory ?? AppContext.BaseDirectory); _repository = new(Path.Combine(root, "MapPreferences"));
        Title = "Интерактивные карты"; Width = 1320; Height = 880; MinWidth = 900; MinHeight = 600;
        var layout = new Grid { ColumnDefinitions = new("*,300"), RowDefinitions = new("Auto,*") };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(12) };
        _toolbar = toolbar;
        var fit = new Button { Content = "Вписать карту" }; fit.Click += (_, _) => _map.Fit();
        var restore = new Button { Content = "Показать скрытые маркеры" };
        restore.Click += (_, _) => { _preferences.HiddenMarkers.Clear(); ChangedPreferences(); };
        toolbar.Children.Add(_maps); toolbar.Children.Add(fit); toolbar.Children.Add(restore);
        Grid.SetColumnSpan(toolbar, 2); layout.Children.Add(toolbar);
        Grid.SetRow(_map, 1); layout.Children.Add(_map);
        var sidebar = new Grid { RowDefinitions = new("Auto,*"), Margin = new Thickness(12) };
        _sidebar = sidebar;
        var info = new StackPanel { Spacing = 10 };
        info.Children.Add(_progress); info.Children.Add(_status); info.Children.Add(_message);
        info.Children.Add(_hideCompleted); info.Children.Add(_categories); info.Children.Add(_search);
        sidebar.Children.Add(info); Grid.SetRow(_markers, 1); sidebar.Children.Add(_markers);
        Grid.SetColumn(sidebar, 1); Grid.SetRow(sidebar, 1); layout.Children.Add(sidebar); Content = layout;
        Grid.SetColumnSpan(_empty, 2); Grid.SetRowSpan(_empty, 2); layout.Children.Add(_empty);
        _maps.SelectionChanged += (_, _) => { if (!_switching && _maps.SelectedIndex >= 0) Open(_installed[_maps.SelectedIndex].Project); };
        _hideCompleted.IsCheckedChanged += (_, _) => { if (!_switching) { _preferences.HideCompleted = _hideCompleted.IsChecked == true; ChangedPreferences(); } };
        _search.TextChanged += (_, _) => FillMarkers();
        _markers.SelectionChanged += (_, _) =>
        {
            if (_markers.SelectedItem is ListBoxItem { Tag: MapMarker marker }) { _map.FocusMarker(marker); ShowCard(marker); }
        };
        _map.MarkerClicked += ShowCard;
        _map.ViewportChanged += SavePreferences;
        _states.Changed += OnState;
        Closed += (_, _) =>
        {
            _closed = true; SavePreferences(); _states.Changed -= OnState; CloseCards(); _map.Dispose();
            if (_steam is not null) _steam.AchievementsChanged -= UpdateAchievementCards;
        };
        Reload(); UpdateState();
        if (_steam is { IsSignedIn: true, IsBusy: false, Achievements.Count: 0 }) _ = _steam.InitializeAsync();
    }

    private void Reload(string? select = null)
    {
        _installed = _library.List(_gameId, m => _message.Text = m);
        if (_steam is not null) foreach (var map in _installed) _steam.LoadMapContent(map.Project);
        bool available = _installed.Count > 0;
        _empty.IsVisible = !available;
        _toolbar.IsVisible = _sidebar.IsVisible = _map.IsVisible = available;
        _maps.IsVisible = _installed.Count > 1;
        _switching = true;
        _maps.ItemsSource = _installed.Select(i => i.Project.Document.Title).ToArray();
        int index = select is null ? 0 : _installed.ToList().FindIndex(i => i.Project.Document.MapId == select);
        _maps.SelectedIndex = _installed.Count > 0 ? Math.Max(0, index) : -1;
        _switching = false;
        if (_maps.SelectedIndex >= 0) Open(_installed[_maps.SelectedIndex].Project);
    }

    private void Open(MapProject project)
    {
        try
        {
            var preferences = _repository.Load("default", project.Document.GameId, project.Document.MapId);
            _map.SetProject(project, preferences);
            SavePreferences(); CloseCards(); _project = project; _preferences = preferences;
            _listSignature = null;
            _switching = true; _hideCompleted.IsChecked = preferences.HideCompleted; _categories.Children.Clear();
            foreach (var category in project.Document.Categories)
            {
                var check = new CheckBox { Content = $"{category.Symbol} {category.Title}", IsChecked = !preferences.HiddenCategories.Contains(category.Id) };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked == true) preferences.HiddenCategories.Remove(category.Id); else preferences.HiddenCategories.Add(category.Id);
                    ChangedPreferences();
                };
                _categories.Children.Add(check);
            }
            _switching = false; _message.Text = "Колесо: масштаб · перетаскивание: перемещение · щелчок: карточка";
            _steam?.LoadMapContent(project);
            Title = project.Document.Title + " — Интерактивная карта"; UpdateState();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { _message.Text = ex.Message; }
    }

    private void OnState(GameStateSnapshot state)
    {
        if (state.GameId != _gameId) return;
        Dispatcher.UIThread.Post(() => { if (!_closed) UpdateState(); });
    }
    private void UpdateState()
    {
        // Resolve through the same lookup as the card instead of a second, case-sensitive ID index.
        _map.SetAchievements(_project is not null && _steam is { IsSignedIn: true }
            ? _project.Document.Markers.Select(m => m.Achievement).OfType<MapAchievement>()
                .Where(a => a.AppId == _steam.AppId).DistinctBy(a => (a.AppId, a.Id))
                .ToDictionary(a => (a.AppId, a.Id), a => _steam.GetAchievement(a.Id, a.Title, a.Description).ConfirmedUnlock)
            : null);
        var snapshot = _states.Get(_gameId); _map.SetState(snapshot);
        _status.Text = snapshot is null ? "Нет актуальных данных игры" : $"{snapshot.Source}\n{snapshot.Message}";
        if (_project is not null)
        {
            int bound = _project.Document.Markers.Count(m => m.Binding is not null || m.Achievement is not null);
            int completed = _project.Document.Markers.Count(m => _map.Resolve(m) == GameObjectStatus.Completed);
        int known = _project.Document.Markers.Count(m => (m.Binding is not null || m.Achievement is not null) &&
            _map.Resolve(m) != GameObjectStatus.Unknown);
        _progress.Text = known > 0
            ? $"Выполнено {completed} / {bound}" + (known < bound ? $" · нет данных: {bound - known}" : "") : $"— / {bound}";
            foreach (var pair in _cards)
                if (_project.Document.Markers.FirstOrDefault(m => m.Id == pair.Key) is { } marker)
                {
                    pair.Value.SetState(StateText(marker));
                    pair.Value.SetProgress(_project.Document, marker, snapshot);
                }
            foreach (var pair in _achievementCards)
                if (_project.Document.Markers.FirstOrDefault(m => m.Id == pair.Key) is { } marker)
                    pair.Value.DataContext = AchievementRow(marker);
        }
        FillMarkers();
    }
    private string StateText(MapMarker marker) => marker.Achievement is { } achievement
        ? $"{achievement.Title} · Steam: {MarkerState.Text(_map.Resolve(marker))}"
        : marker.Binding is null ? "Справочный маркер (без синхронизации)" : MarkerState.Text(_map.Resolve(marker));
    private void FillMarkers()
    {
        if (_project is null) return;
        string search = _search.Text ?? "";
        var rows = _project.Document.Markers.Where(m => _map.IsMarkerVisible(m) && m.Title.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(m => (Marker: m, Text: m.Title + "\n" + StateText(m))).ToArray();
        string signature = System.Text.Json.JsonSerializer.Serialize(rows.Select(r => new[] { r.Marker.Id, r.Text }));
        if (_listSignature == signature) return;
        _listSignature = signature;
        _markers.ItemsSource = rows.Select(r => new ListBoxItem { Content = r.Text, Tag = r.Marker }).ToArray();
    }
    private void ShowCard(MapMarker marker)
    {
        if (_project is null) return;
        if (marker.Achievement is not null)
        {
            if (_achievementCards.TryGetValue(marker.Id, out var opened)) { opened.Activate(); return; }
            var detail = new AchievementDetailsWindow { DataContext = AchievementRow(marker) };
            detail.SetMapDescription(_project, marker);
            _achievementCards.Add(marker.Id, detail);
            detail.Closed += (_, _) => _achievementCards.Remove(marker.Id);
            detail.Show(this);
            return;
        }
        if (_cards.TryGetValue(marker.Id, out var existing)) { existing.Activate(); return; }
        try
        {
            var card = new MarkerDetailsWindow(_project, marker, StateText(marker), () =>
            { _preferences.HiddenMarkers.Add(marker.Id); ChangedPreferences(); });
            SetAchievements(card, marker);
            card.SetProgress(_project.Document, marker, _states.Get(_gameId));
            _cards.Add(marker.Id, card); card.Closed += (_, _) => _cards.Remove(marker.Id); card.Show(this);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { _message.Text = ex.Message; }
    }
    private void SetAchievements(MarkerDetailsWindow card, MapMarker marker)
    {
        if (_steam is null || _project is null) return;
        card.MissionContent = missionId => MissionAchievementsPanel.Create(_steam.GetMissionAchievements(missionId),
            achievement =>
            {
                var detail = new AchievementDetailsWindow { DataContext = achievement }; detail.Follow(_steam);
                _ = detail.ShowDialog(card);
            });
    }
    private SteamAchievementViewModel AchievementRow(MapMarker marker)
    {
        var achievement = marker.Achievement!;
        if (_steam?.AppId == achievement.AppId) return _steam.GetAchievement(achievement.Id, achievement.Title, achievement.Description);
        var guide = _project?.Document.AchievementGuides.FirstOrDefault(g => g.AppId == achievement.AppId &&
            string.Equals(g.Id, achievement.Id, StringComparison.OrdinalIgnoreCase));
        return new(new(achievement.Id, guide?.Title ?? achievement.Title, guide?.Description ?? achievement.Description, "", "", null, null), guide?.Guide)
        { Tags = guide?.Tags ?? [], ScreenshotAssets = guide?.Screenshots.Select(_project!.GetAsset).ToArray() ?? [] };
    }
    private void UpdateAchievementCards()
    {
        if (_project is null || _closed) return;
        UpdateState();
        foreach (var pair in _cards)
            if (_project.Document.Markers.FirstOrDefault(m => m.Id == pair.Key) is { } marker)
                pair.Value.SetProgress(_project.Document, marker, _states.Get(_gameId));
    }
    private void CloseCards()
    {
        foreach (var card in _cards.Values.ToArray()) card.Close(); _cards.Clear();
        foreach (var card in _achievementCards.Values.ToArray()) card.Close(); _achievementCards.Clear();
    }
    private void ChangedPreferences() { _map.Refresh(); FillMarkers(); SavePreferences(); }
    private void SavePreferences()
    {
        if (_project is null) return;
        try { _repository.Save("default", _gameId, _project.Document.MapId, _preferences); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _message.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
    }
}
