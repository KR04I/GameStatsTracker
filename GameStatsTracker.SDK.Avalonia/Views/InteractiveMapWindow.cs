using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
    private readonly Button _restore = new() { Content = "Показать скрытые маркеры" };
    private readonly StackPanel _categories = new() { Spacing = 6 };
    private readonly TextBlock _status = new() { MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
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
    private readonly Canvas _overlay = new() { ClipToBounds = true };
    private readonly List<Bitmap> _photos = [];
    private MapMarker? _selectedMarker;
    private Control? _details;
    private Border? _card;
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

        var layout = new Grid { Classes = { "mapPanel" }, ColumnDefinitions = new("*,280"), RowDefinitions = new("Auto,*") };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(12) };
        _toolbar = toolbar;
        var fit = new Button { Content = "Вписать карту" }; fit.Click += (_, _) => _map.Fit();
        _restore.Click += (_, _) =>
        {
            if (_project is null) return;
            var hidden = _project.Document.Markers.Where(m => _preferences.HiddenMarkers.Contains(m.Id)).ToArray();
            foreach (var marker in hidden) RestoreMarker(marker);
            ChangedPreferences();
        };
        toolbar.Children.Add(_maps); toolbar.Children.Add(fit); toolbar.Children.Add(_restore);
        Grid.SetColumnSpan(toolbar, 2); layout.Children.Add(toolbar);
        Grid.SetRow(_map, 1); layout.Children.Add(_map);
        Grid.SetRow(_overlay, 1); layout.Children.Add(_overlay);
        _overlay.SizeChanged += (_, _) => PositionCard();
        _map.ViewportChanged += PositionCard;
        _map.PointerPressed += (_, _) => CloseCards();
        layout.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _card is null) return;
            CloseCards(); e.Handled = true;
        };
        var sidebar = new Grid { RowDefinitions = new("Auto,*,Auto,*"), RowSpacing = 8, Margin = new Thickness(12) };
        _sidebar = sidebar;
        var info = new StackPanel { Spacing = 10 };
        info.Children.Add(_progress); info.Children.Add(_status); info.Children.Add(_message);
        info.Children.Add(_hideCompleted);
        sidebar.Children.Add(info);
        var categories = new ScrollViewer { Content = _categories };
        Grid.SetRow(categories, 1); sidebar.Children.Add(categories);
        Grid.SetRow(_search, 2); sidebar.Children.Add(_search);
        Grid.SetRow(_markers, 3); sidebar.Children.Add(_markers);
        Grid.SetColumn(sidebar, 1); Grid.SetRow(sidebar, 1); layout.Children.Add(sidebar); Content = layout;
        Grid.SetColumnSpan(_empty, 2); Grid.SetRowSpan(_empty, 2); layout.Children.Add(_empty);
        _maps.SelectionChanged += (_, _) => { if (!_switching && _maps.SelectedIndex >= 0) Open(_installed[_maps.SelectedIndex].Project); };
        _hideCompleted.IsCheckedChanged += (_, _) => { if (!_switching) { _preferences.HideCompleted = _hideCompleted.IsChecked == true; ChangedPreferences(); } };
        _search.TextChanged += (_, _) => FillMarkers();
        _markers.SelectionChanged += (_, _) =>
        {
            if (_markers.SelectedItem is ListBoxItem { Tag: MapMarker marker })
            {
                if (!_map.IsMarkerVisible(marker)) { _markers.SelectedIndex = -1; return; }
                _map.FocusMarker(marker); ShowCard(marker);
            }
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
                var check = new CheckBox { Content = $"{category.Symbol} {category.Title}", Tag = category.Id };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (_switching) return;
                    if (check.IsChecked == true)
                    {
                        preferences.HiddenCategories.Remove(category.Id);
                        foreach (var marker in project.Document.Markers.Where(m => m.CategoryId == category.Id))
                            preferences.HiddenMarkers.Remove(marker.Id);
                    }
                    else preferences.HiddenCategories.Add(category.Id);
                    ChangedPreferences();
                };
                _categories.Children.Add(check);
            }
            SyncVisibility(); _message.Text = "Колесо: масштаб · перетаскивание: перемещение · щелчок: карточка";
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
        ToolTip.SetTip(_status, _status.Text);
        if (_project is not null)
        {
            int bound = _project.Document.Markers.Count(m => m.Binding is not null || m.Achievement is not null);
            int completed = _project.Document.Markers.Count(m => _map.Resolve(m) == GameObjectStatus.Completed);
        int known = _project.Document.Markers.Count(m => (m.Binding is not null || m.Achievement is not null) &&
            _map.Resolve(m) != GameObjectStatus.Unknown);
        _progress.Text = known > 0
            ? $"Выполнено {completed} / {bound}" + (known < bound ? $" · нет данных: {bound - known}" : "") : $"— / {bound}";
            if (_selectedMarker is { } marker)
            {
                if (!_map.IsMarkerVisible(marker)) CloseCards();
                else if (_details is MarkerDetailsView details)
                {
                    details.SetState(StateText(marker));
                    details.SetProgress(_project.Document, marker, snapshot);
                }
                else if (_details is AchievementDetailsView achievement) achievement.DataContext = AchievementRow(marker);
            }
        }
        FillMarkers();
    }
    private string StateText(MapMarker marker) => marker.Achievement is { } achievement
        ? $"{achievement.Title} · Steam: {MarkerState.Text(_map.Resolve(marker))}"
        : marker.Binding is null ? "Справочный маркер (без синхронизации)" : MarkerState.Text(_map.Resolve(marker));
    private void SyncVisibility()
    {
        if (_project is null) return;
        _switching = true;
        try
        {
            _hideCompleted.IsChecked = _preferences.HideCompleted;
            _restore.IsEnabled = _project.Document.Markers.Any(m => _preferences.HiddenMarkers.Contains(m.Id));
            foreach (var check in _categories.Children.OfType<CheckBox>())
            {
                if (check.Tag is not string id) continue;
                var markers = _project.Document.Markers.Where(m => m.CategoryId == id).ToArray();
                int hidden = markers.Count(m => _preferences.HiddenMarkers.Contains(m.Id));
                check.IsChecked = _preferences.HiddenCategories.Contains(id) || (hidden > 0 && hidden == markers.Length)
                    ? false : hidden == 0 ? true : null;
            }
        }
        finally { _switching = false; }
    }

    private void RestoreMarker(MapMarker marker)
    {
        _preferences.HiddenMarkers.Remove(marker.Id);
        _preferences.HiddenCategories.Remove(marker.CategoryId);
        if (_map.Resolve(marker) == GameObjectStatus.Completed) _preferences.HideCompleted = false;
    }

    private ListBoxItem MarkerItem(MapMarker marker, string text, bool hidden)
    {
        if (!hidden) return new ListBoxItem { Content = text, Tag = marker };
        var show = new Button { Content = "Показать маркер", Tag = marker.Id };
        show.Click += (_, e) =>
        {
            e.Handled = true;
            RestoreMarker(marker);
            ChangedPreferences();
            _map.FocusMarker(marker);
            ShowCard(marker);
        };
        var row = new StackPanel { Spacing = 4 };
        row.Children.Add(new TextBlock { Text = marker.Title, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, Opacity = 0.7 });
        row.Children.Add(show);
        return new ListBoxItem { Content = row, Tag = marker };
    }

    private void FillMarkers()
    {
        if (_project is null) return;
        string search = _search.Text ?? "";
        var rows = _project.Document.Markers.Where(m => (_map.IsMarkerVisible(m) || _preferences.HiddenMarkers.Contains(m.Id)) && (m.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                GameStatsTracker.Core.TrackerLanguage.Text(m.Title, false).Contains(search, StringComparison.OrdinalIgnoreCase)))
            .Select(m => (Marker: m, Text: m.Title + "\n" + StateText(m), Hidden: _preferences.HiddenMarkers.Contains(m.Id))).ToArray();
        string signature = System.Text.Json.JsonSerializer.Serialize(rows.Select(r => new { r.Marker.Id, r.Text, r.Hidden }));
        if (_listSignature == signature) return;
        _listSignature = signature;
        _markers.ItemsSource = rows.Select(r => MarkerItem(r.Marker, r.Text, r.Hidden)).ToArray();
    }
    private void ShowCard(MapMarker marker)
    {
        if (_project is null) return;
        CloseCards(clearSelection: false);
        try
        {
            if (marker.Achievement is not null)
            {
                var detail = new AchievementDetailsView { DataContext = AchievementRow(marker) };
                _details = detail;
                AchievementDetailsWindow.SetMapDescription(detail, _project, marker, _photos, this);
            }
            else
            {
                var card = new MarkerDetailsView(_project, marker, StateText(marker), () =>
                { _preferences.HiddenMarkers.Add(marker.Id); ChangedPreferences(); });
                _details = card;
                SetAchievements(card);
                card.SetProgress(_project.Document, marker, _states.Get(_gameId));
            }
            var close = new Button { Content = "×", HorizontalAlignment = HorizontalAlignment.Right, FontSize = 18 };
            close.Click += (_, _) => CloseCards();
            var body = new Grid { RowDefinitions = new("Auto,*") };
            body.Children.Add(close);
            Grid.SetRow(_details, 1); body.Children.Add(_details);
            _card = new Border
            {
                Child = body, Classes = { "surface" },
                BorderBrush = new SolidColorBrush(Color.Parse("#72869D")), BorderThickness = new Thickness(1),
                Padding = new Thickness(6), CornerRadius = new CornerRadius(10)
            };
            _selectedMarker = marker;
            _map.Select(marker.Id);
            _overlay.Children.Add(_card);
            _card.SizeChanged += (_, _) => PositionCard();
            PositionCard();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { CloseCards(); _message.Text = ex.Message; }
    }
    private void PositionCard()
    {
        if (_card is null || _selectedMarker is not { } marker) return;
        double w = _overlay.Bounds.Width, h = _overlay.Bounds.Height;
        if (w <= 16 || h <= 16) return;
        var (x, y) = _map.Viewport.ToScreen(marker.U, marker.V);
        _card.IsVisible = x >= 0 && x <= w && y >= 0 && y <= h;
        double width = Math.Min(460, w - 16);
        double above = y - 28, below = h - y - 28;
        bool onTop = above >= 480 || above >= below;
        _card.Width = width;
        _card.MaxHeight = Math.Min(h - 16, Math.Clamp(onTop ? above : below, 180, 580));
        double height = Math.Min(_card.Bounds.Height, _card.MaxHeight);
        Canvas.SetLeft(_card, Math.Clamp(x - width / 2, 8, w - width - 8));
        Canvas.SetTop(_card, Math.Clamp(onTop ? y - height - 20 : y + 20, 8, h - height - 8));
    }
    private void SetAchievements(MarkerDetailsView card)
    {
        if (_steam is null || _project is null) return;
        card.MissionContent = missionId => MissionAchievementsPanel.Create(_steam.GetMissionAchievements(missionId),
            achievement =>
            {
                var detail = new AchievementDetailsWindow { DataContext = achievement }; detail.Follow(_steam);
                GameStatsTracker.SDK.GameNavigation.ShowDetails(this, detail);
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
    }
    private void CloseCards(bool clearSelection = true)
    {
        _overlay.Children.Clear();
        (_details as IDisposable)?.Dispose();
        foreach (var photo in _photos) photo.Dispose();
        _photos.Clear();
        _card = null; _details = null; _selectedMarker = null;
        _map.Select(null);
        if (clearSelection) _markers.SelectedIndex = -1;
    }
    private void ChangedPreferences()
    {
        if (_selectedMarker is { } marker && !_map.IsMarkerVisible(marker)) CloseCards();
        SyncVisibility(); _map.Refresh(); FillMarkers(); SavePreferences();
    }
    private void SavePreferences()
    {
        if (_project is null) return;
        try { _repository.Save("default", _gameId, _project.Document.MapId, _preferences); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _message.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
    }
}
