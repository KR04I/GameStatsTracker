using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Games.Gta3De.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GameStatsTracker.DevTools;

public sealed class AchievementEditorWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ISteamDataProvider _provider;
    private readonly AchievementGuideStore? _store;
    private readonly ComboBox _game = new() { ItemsSource = new[] { "GTA III — Definitive Edition (1546970)", "BioShock: Legacy Edition (409710)" }, SelectedIndex = 0 };
    private int _selectedGame;
    private int AppId => _selectedGame == 1 ? 409710 : 1546970;
    private readonly TextBox _profile = new() { PlaceholderText = "Steam ID публичного профиля с игровой статистикой" };
    private readonly ListBox _list = new();
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsEnabled = false };
    private readonly TextBlock _condition = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Button _save = new() { Content = "Сохранить описание", IsEnabled = false };
    private readonly Button _load = new() { Content = "Загрузить из Steam" };
    private bool _changing;
    private bool _closed;
    private Row? _selected;
    private string _saved = "";
    private readonly StackPanel _missions = new() { Spacing = 4 };
    private string[] _savedMissions = [];
    private readonly List<string> _screenshots = [];
    private string[] _savedScreenshots = [];
    private readonly StackPanel _screenshotRows = new() { Spacing = 6 };
    private sealed record StatisticOption(string Id, string Name)
    {
        public override string ToString() => Name;
    }
    private readonly ComboBox _statistic = new() { IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _target = new() { Minimum = 1, Maximum = 1000000000, Value = 20, IsEnabled = false };
    private AchievementStatisticBinding? _savedStatistic;
    private AchievementStatisticBinding? SelectedStatistic => AppId == 1546970 && _statistic.SelectedItem is StatisticOption { Id.Length: > 0 } option
        ? new(option.Id, _target.Value ?? 0) : null;
    private readonly List<Bitmap> _icons = [];
    private readonly SteamImageCache _imageCache;
    private string[] SelectedMissions => _missions.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).OrderBy(id => id).ToArray();
    private bool Dirty => _selected is not null && (_text.Text != _saved || !SelectedMissions.SequenceEqual(_savedMissions) ||
        SelectedStatistic != _savedStatistic || !_screenshots.SequenceEqual(_savedScreenshots));
    private sealed record Row(SteamAchievement Achievement)
    {
        public override string ToString() => $"{Achievement.Title} · {Achievement.Id}";
    }

    public AchievementEditorWindow()
    {
        _imageCache = new(_http, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker", "SteamCache", "images"));
        _list.ItemTemplate = new FuncDataTemplate<Row>((row, scope) =>
        {
            var image = new Image { Width = 40, Height = 40 };
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { image,
                new TextBlock { Text = row?.ToString(), VerticalAlignment = VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap } } };
            if (row is not null) _ = LoadIconAsync(image, row.Achievement.IconUrl);
            return panel;
        });
        _provider = new SteamCommunityDataProvider(_http);
        Title = "DevTools · Описания достижений"; Width = 1080; Height = 760; MinWidth = 850; MinHeight = 550;
        string? root = AchievementGuideStore.FindWorkspace();
        if (root is not null) _store = new(Path.Combine(root, "GameStatsTracker.Desktop", "Assets", "AchievementGuides"));
        var grid = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 12 };
        var top = new StackPanel { Spacing = 8, Children = { _game,
            new TextBlock { Text = "Каталог берётся из публичной статистики Steam. Личный прогресс в редактор не сохраняется.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, _profile, _load } };
        grid.Children.Add(top);
        Grid.SetRow(_status, 1); grid.Children.Add(_status);
        var body = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 20 };
        body.Children.Add(_list);
        var right = new Grid { RowDefinitions = new("Auto,Auto,*,150,Auto,Auto"), RowSpacing = 12 };
        right.Children.Add(_condition);
        var label = new TextBlock { Text = "Дополнительное руководство (обычный текст)" }; Grid.SetRow(label, 1); right.Children.Add(label);
        Grid.SetRow(_text, 2); right.Children.Add(_text);
        var discard = new Button { Content = "Отменить изменения" };
        discard.Click += (_, _) => { _text.Text = _saved; SetMissionChecks(_savedMissions); SetStatistic(_savedStatistic); SetScreenshots(_savedScreenshots); _save.IsEnabled = false; _status.Text = "Несохранённые изменения отменены."; };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _save, discard } };
        var missionScroll = new ScrollViewer { Content = _missions };
        var loadQuests = new Button { Content = "Загрузить задания BioShock из ConfigINI.IBF" };
        loadQuests.Click += async (_, _) =>
        {
            if (AppId != BioShockGame.SteamAppId) { _status.Text = "Выберите BioShock."; return; }
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "ConfigINI.IBF установленной BioShock", AllowMultiple = false });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } file) return;
                var selected = SelectedMissions;
                FillMissions(BioShockProgressCatalog.ReadQuests(File.ReadAllText(file)).Select(q => (q.Id, q.Title)), selected);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        };
        var missionGroup = new Expander { Header = "Связанные миссии / задания (можно выбрать несколько)",
            Content = new DockPanel { Children = { loadQuests, missionScroll } }, IsExpanded = true };
        DockPanel.SetDock(loadQuests, Dock.Top);
        Grid.SetRow(missionGroup, 3); right.Children.Add(missionGroup);
        foreach (var mission in Gta3DeMissionCatalog.All)
        {
            var check = new CheckBox { Content = mission.Title + " · " + mission.Id, Tag = mission.Id, IsEnabled = false };
            check.IsCheckedChanged += (_, _) => _save.IsEnabled = Dirty;
            _missions.Children.Add(check);
        }
        _statistic.ItemsSource = new[] { new StatisticOption("", "Не привязывать статистику") }
            .Concat(Gta3DeStatisticCatalog.All.Select(s => new StatisticOption(s.Id, s.Name))).ToArray();
        _statistic.SelectedIndex = 0;
        var statisticGroup = new StackPanel { Spacing = 6, Children = {
            new TextBlock { Text = "Статистика достижения", FontWeight = Avalonia.Media.FontWeight.SemiBold }, _statistic,
            new TextBlock { Text = "Цель (задаётся разработчиком, например 20)" }, _target,
            new TextBlock { Text = "Текущий результат берётся из игры. При превышении цели показывается 100%. Статус Steam не изменяется.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }
        } };
        _statistic.SelectionChanged += (_, _) => { _target.IsEnabled = _selected is not null && SelectedStatistic is not null; _save.IsEnabled = Dirty; };
        _target.ValueChanged += (_, _) => _save.IsEnabled = Dirty;
        Grid.SetRow(statisticGroup, 4); right.Children.Add(statisticGroup);
        Grid.SetRow(actions, 5); right.Children.Add(actions);
        var addScreenshot = new Button { Content = "Добавить скриншоты к руководству" };
        addScreenshot.Click += async (_, _) =>
        {
            if (_selected is null || _store is null) { _status.Text = "Выберите достижение."; return; }
            try
            {
                var selected = _selected;
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Скриншоты руководства", AllowMultiple = true,
                    FileTypeFilter = [new("Изображения") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }] });
                if (_selected != selected) return;
                if (_screenshots.Count + files.Count > 20) throw new InvalidDataException("Не более 20 скриншотов на достижение.");
                foreach (var file in files)
                    _screenshots.Add(_store.ImportScreenshot(file.TryGetLocalPath() ?? throw new InvalidDataException("Выберите локальный файл.")));
                RefreshScreenshots(); _save.IsEnabled = Dirty;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _status.Text = ex.Message; }
        };
        var rightLayout = new StackPanel { Spacing = 12, Children = { right, addScreenshot, _screenshotRows } };
        right.MinHeight = 520;
        var rightScroll = new ScrollViewer { Content = rightLayout };
        Grid.SetColumn(rightScroll, 1); body.Children.Add(rightScroll); Grid.SetRow(body, 3); grid.Children.Add(body);
        var path = new TextBlock { Text = _store?.GetPath(1546970) ?? "Исходники проекта не найдены. Запустите DevTools из репозитория.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Grid.SetRow(path, 4); grid.Children.Add(path); Content = grid;
        _game.SelectionChanged += (_, _) =>
        {
            if (_changing || _game.SelectedIndex == _selectedGame) return;
            if (Dirty)
            {
                _changing = true; _game.SelectedIndex = _selectedGame; _changing = false;
                _status.Text = "Сначала сохраните или отмените изменения."; return;
            }
            _selectedGame = _game.SelectedIndex;
            _changing = true; _list.ItemsSource = null; _selected = null; _changing = false;
            _saved = ""; _savedMissions = []; _text.Text = ""; _text.IsEnabled = _save.IsEnabled = false;
            _savedScreenshots = []; SetScreenshots([]);
            _savedStatistic = null; SetStatistic(null); _statistic.IsEnabled = _target.IsEnabled = false;
            LoadMissionOptions();
            statisticGroup.IsVisible = AppId == 1546970;
            path.Text = _store?.GetPath(AppId) ?? "Исходники проекта не найдены.";
            _condition.Text = "Загрузите достижения выбранной игры.";
            LoadSavedCatalog();
        };
        _load.IsEnabled = _store is not null;
        _load.Click += async (_, _) => await LoadAsync();
        _save.Click += (_, _) => Save();
        _list.SelectionChanged += (_, _) => Select();
        _text.TextChanged += (_, _) => _save.IsEnabled = Dirty;
        // Reuse the developer's chosen account, never a hard-coded third-party profile.
        try
        {
            string accountPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker", "steam-account.json");
            if (File.Exists(accountPath)) _profile.Text = System.Text.Json.JsonSerializer.Deserialize<string>(File.ReadAllText(accountPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        Closing += (_, e) =>
        {
            if (Dirty)
            { e.Cancel = true; _status.Text = "Есть несохранённое описание. Сохраните его или верните исходный текст перед закрытием."; }
        };
        Closed += (_, _) => { _closed = true; _lifetime.Cancel(); _http.Dispose(); foreach (var icon in _icons) icon.Dispose(); };
        LoadSavedCatalog();
    }

    private async Task LoadAsync()
    {
        if (Dirty) { _status.Text = "Сначала сохраните текущее описание и связи."; return; }
        string id = _profile.Text?.Trim() ?? "";
        if (!SteamOpenId.IsSteamId(id)) { _status.Text = "Введите Steam ID64 открытого профиля (17 цифр)."; return; }
        _load.IsEnabled = _game.IsEnabled = false; _status.Text = "Загрузка каталога Steam…";
        try
        {
            var data = await _provider.GetAchievementsAsync(id, AppId, _lifetime.Token);
            if (_closed) return;
            if (data.Availability != SteamDataAvailability.Available) { _status.Text = data.Message; return; }
            _store?.SaveDefinitions(AppId, data.Value.Achievements);
            _changing = true; _list.ItemsSource = data.Value.Achievements.Select(a => new Row(a)).ToArray(); _selected = null; _changing = false;
            _text.Text = ""; _text.IsEnabled = false; _save.IsEnabled = false; _condition.Text = "Выберите достижение в списке.";
            _savedScreenshots = []; SetScreenshots([]);
            _savedStatistic = null; SetStatistic(null); _statistic.IsEnabled = _target.IsEnabled = false;
            foreach (var check in _missions.Children.OfType<CheckBox>()) { check.IsChecked = false; check.IsEnabled = false; }
            _status.Text = $"Загружено достижений: {data.Value.Achievements.Count}. После сохранения пересоберите Desktop, чтобы включить описания в приложение.";
        }
        catch (Exception ex) when (ex is SteamCommunityException or HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { if (!_closed) _status.Text = ex is SteamCommunityException ? ex.Message : "Не удалось загрузить каталог. Проверьте сеть и приватность профиля."; }
        finally { if (!_closed) _load.IsEnabled = _game.IsEnabled = true; }
    }

    private void Select()
    {
        if (_changing) return;
        if (Dirty)
        {
            _changing = true; _list.SelectedItem = _selected; _changing = false;
            _status.Text = "Сначала сохраните текущее описание."; return;
        }
        if (_list.SelectedItem is not Row row || _store is null) return;
        try
        {
            var document = _store.Read(AppId);
            string text = document.Achievements.GetValueOrDefault(row.Achievement.Id) ?? "";
            _savedMissions = (document.MissionLinks.GetValueOrDefault(row.Achievement.Id) ?? []).OrderBy(id => id).ToArray();
            _savedScreenshots = document.Screenshots.GetValueOrDefault(row.Achievement.Id) ?? [];
            SetScreenshots(_savedScreenshots);
            SetMissionChecks(_savedMissions);
            _savedStatistic = document.StatisticLinks.GetValueOrDefault(row.Achievement.Id);
            SetStatistic(_savedStatistic);
            _selected = row; _saved = text; _text.Text = text; _text.IsEnabled = true; _save.IsEnabled = false;
            _statistic.IsEnabled = AppId == 1546970;
            _target.IsEnabled = SelectedStatistic is not null;
            _condition.Text = row.Achievement.Title + "\n" + row.Achievement.Description + "\nAPI ID: " + row.Achievement.Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { _status.Text = "Не удалось прочитать JSON: " + ex.Message; }
    }

    private void Save()
    {
        if (_selected is null || _store is null) return;
        try
        {
            if (SelectedStatistic is { Target: <= 0 }) { _status.Text = "Укажите положительную цель статистики."; return; }
            _store.Save(AppId, _selected.Achievement.Id, _text.Text ?? "", SelectedMissions, SelectedStatistic, AppId == 1546970,
                _screenshots.ToArray(), _selected.Achievement);
            _savedStatistic = SelectedStatistic;
            _savedMissions = SelectedMissions;
            _savedScreenshots = _screenshots.ToArray();
            _saved = _text.Text ?? ""; _save.IsEnabled = false;
            _status.Text = "Описание сохранено в JSON. Пересоберите Desktop для публикации пользователям.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { _status.Text = "Ошибка сохранения: " + ex.Message; }
    }

    private void SetMissionChecks(string[] ids)
    {
        foreach (string id in ids.Where(id => !_missions.Children.OfType<CheckBox>().Any(c => (string)c.Tag! == id)))
            AddMission(id, id);
        foreach (var check in _missions.Children.OfType<CheckBox>())
        { check.IsChecked = ids.Contains((string)check.Tag!); check.IsEnabled = true; }
    }

    private void AddMission(string id, string title)
    {
        var check = new CheckBox { Content = title + " · " + id, Tag = id, IsEnabled = _selected is not null };
        check.IsCheckedChanged += (_, _) => _save.IsEnabled = Dirty;
        _missions.Children.Add(check);
    }
    private void FillMissions(IEnumerable<(string Id, string Title)> entries, string[] selected)
    {
        _missions.Children.Clear();
        foreach (var entry in entries) AddMission(entry.Id, entry.Title);
        SetMissionChecks(selected);
    }
    private void LoadMissionOptions()
    {
        try
        {
            if (AppId == 1546970) FillMissions(Gta3DeMissionCatalog.All.Select(m => (m.Id, m.Title)), []);
            else if (BioShockProgressCatalog.FindConfiguration() is { } path)
                FillMissions(BioShockProgressCatalog.ReadQuests(File.ReadAllText(path)).Select(q => (q.Id, q.Title)), []);
            else { _missions.Children.Clear(); _status.Text = "Для списка заданий выберите ConfigINI.IBF установленной BioShock."; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _missions.Children.Clear(); _status.Text = ex.Message; }
    }
    private void LoadSavedCatalog()
    {
        if (_store is null) return;
        try
        {
            var document = _store.Read(AppId);
            _list.ItemsSource = document.Definitions.Values.Select(a => new Row(a)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _status.Text = ex.Message; }
    }
    private void SetScreenshots(IEnumerable<string> paths)
    { _screenshots.Clear(); _screenshots.AddRange(paths); RefreshScreenshots(); }
    private void RefreshScreenshots()
    {
        _screenshotRows.Children.Clear();
        foreach (string path in _screenshots.ToArray())
        {
            var remove = new Button { Content = "Удалить скриншот: " + Path.GetFileName(path) };
            remove.Click += (_, _) => { _screenshots.Remove(path); RefreshScreenshots(); _save.IsEnabled = Dirty; };
            _screenshotRows.Children.Add(remove);
        }
    }

    private void SetStatistic(AchievementStatisticBinding? binding)
    {
        var options = ((IEnumerable<StatisticOption>)_statistic.ItemsSource!).ToList();
        if (binding is not null && options.All(o => o.Id != binding.StatisticId))
        {
            options.Add(new(binding.StatisticId, "Неизвестный счётчик: " + binding.StatisticId));
            _statistic.ItemsSource = options.ToArray();
        }
        _statistic.SelectedItem = options.First(o => o.Id == (binding?.StatisticId ?? ""));
        _target.Value = binding?.Target ?? 20;
    }

    private async Task LoadIconAsync(Image image, string url)
    {
        try
        {
            byte[]? bytes = await _imageCache.GetAsync(url, _lifetime.Token);
            if (_closed || bytes is null) return;
            using var stream = new MemoryStream(bytes);
            var bitmap = Bitmap.DecodeToWidth(stream, 40); _icons.Add(bitmap); image.Source = bitmap;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ArgumentException) { }
    }
}
