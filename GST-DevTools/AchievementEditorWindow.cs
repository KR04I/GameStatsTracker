using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Maps.Avalonia;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.DevTools;

/// <summary>Edits package content through the same undo history as the map; no source-tree writes.</summary>
public sealed class AchievementEditorWindow : Window
{
    private readonly EditorSession _session;
    private readonly Action _changed;
    private readonly int _appId;
    private readonly ListBox _list = new();
    private readonly TextBox _search = new() { PlaceholderText = "Поиск достижения по названию или ID" };
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 150 };
    private readonly TextBlock _condition = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _missions = new() { Spacing = 4 };
    private readonly TextBox _missionId = new() { PlaceholderText = "Внутренний ID задания / миссии" };
    private readonly ComboBox _statistic = new();
    private readonly NumericUpDown _target = new() { Minimum = 1, Maximum = 1000000000, Value = 20 };
    private readonly StackPanel _screenshots = new() { Spacing = 10 };
    private readonly List<string> _paths = [];
    private readonly Dictionary<string, byte[]> _pending = [];
    private readonly List<Bitmap> _images = [];
    private readonly Dictionary<string, Bitmap> _icons = [];
    private readonly Dictionary<string, SteamIcon> _steamIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _cacheDirectory;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Button _reloadIcons = new() { Content = "Обновить иконки из Steam", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _embedIcons = new() { Content = "Включить иконки в .gstmap", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _iconStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brushes.Gray };
    private Task _iconLoadTask = Task.CompletedTask;
    private readonly Button _apply = new() { Content = "Сохранить достижение" };
    private readonly Grid _properties = new() { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };
    private MapAchievementGuide? _selected;
    private bool _dirty;
    private bool _filling;
    private sealed record Row(MapAchievementGuide Guide)
    { public override string ToString() => Guide.Title + " · " + Guide.Id; }
    private sealed record StatisticOption(string Id, string Title)
    { public override string ToString() => Title; }
    private sealed record SteamIcon(byte[] Data, Bitmap Bitmap, string Extension);
    private sealed record IconCatalog(int AppId, List<SteamAchievement> Achievements);

    public AchievementEditorWindow() : this(new EditorSession(), () => { }, 1546970) { }
    public AchievementEditorWindow(EditorSession session, Action changed, int appId, string? selectedId = null,
        HttpClient? http = null, string? iconCacheDirectory = null)
    {
        _session = session; _changed = changed; _appId = appId;
        _ownsHttp = http is null; _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _cacheDirectory = iconCacheDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GST-DevTools", "SteamCache");
        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) =>
        {
            Bitmap? bitmap = row is null ? null : LocalIcon(row.Guide) ?? _steamIcons.GetValueOrDefault(row.Guide.Id)?.Bitmap;
            Control image = bitmap is not null ? new Image { Width = 40, Height = 40, Stretch = Stretch.Uniform, Source = bitmap } :
                new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Color.Parse("#333842")), CornerRadius = new CornerRadius(4),
                    Child = new TextBlock { Text = "?", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            ToolTip.SetTip(image, bitmap is not null ? "Иконка достижения" : "Иконки нет в карте. Она будет загружена с публичной страницы Steam при наличии сети.");
            var title = new StackPanel { Spacing = 3, Children = {
                new TextBlock { Text = row?.Guide.Title, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = row?.Guide.Id, Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap } } };
            var content = new Grid { ColumnDefinitions = new("40,*"), ColumnSpacing = 10 };
            content.Children.Add(image); Grid.SetColumn(title, 1); content.Children.Add(title);
            return content;
        });
        Title = "GST-DevTools · Руководства достижений"; Width = 1180; Height = 850; MinWidth = 900; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var grid = new Grid { Margin = new Thickness(20), ColumnDefinitions = new("320,*"), RowDefinitions = new("Auto,*,Auto"), ColumnSpacing = 20, RowSpacing = 12 };
        var heading = new TextBlock { Text = "Руководства · связи с заданиями · скриншоты", FontSize = 22 };
        grid.Children.Add(heading); Grid.SetColumnSpan(heading, 2);
        var nav = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10 };
        nav.Children.Add(_search); Grid.SetRow(_list, 1); nav.Children.Add(_list); Grid.SetRow(nav, 1); grid.Children.Add(nav);
        var iconTools = new StackPanel { Spacing = 8, Children = { _reloadIcons, _embedIcons, _iconStatus } };
        Grid.SetRow(iconTools, 2); nav.Children.Add(iconTools);
        _reloadIcons.Click += async (_, _) => await LoadSteamIconsAsync(refresh: true);
        _embedIcons.Click += (_, _) => EmbedSteamIcons();
        _properties.Children.Add(_condition);
        var sections = new StackPanel { Spacing = 14 };
        sections.Children.Add(new Expander { Header = "Руководство разработчика", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch, Content = _text });
        var addMission = new Button { Content = "+ Связать ID" };
        addMission.Click += (_, _) =>
        {
            string id = _missionId.Text?.Trim() ?? "";
            if (id.Length is < 1 or > 160) { _status.Text = "Укажите внутренний ID задания (не название)."; return; }
            var existing = _missions.Children.OfType<CheckBox>().FirstOrDefault(c => (string)c.Tag! == id);
            if (existing is null) AddMission(id, id, true); else existing.IsChecked = true;
            MarkDirty(); _missionId.Text = "";
        };
        var loadQuests = new Button { Content = "Загрузить задания BioShock из ConfigINI.IBF…", IsVisible = appId == BioShockGame.SteamAppId };
        loadQuests.Click += async (_, _) =>
        {
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "ConfigINI.IBF", AllowMultiple = false });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                foreach (var quest in BioShockProgressCatalog.ReadQuests(File.ReadAllText(path)))
                    if (!_missions.Children.OfType<CheckBox>().Any(c => (string)c.Tag! == quest.Id)) AddMission(quest.Id, quest.Title, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        };
        sections.Children.Add(new Expander { Header = "Связанные миссии / задания", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { loadQuests, _missionId, addMission, new ScrollViewer { Content = _missions, MaxHeight = 210 } } } });
        _statistic.ItemsSource = new[] { new StatisticOption("", "Без счётчика статистики") }.Concat(Gta3DeStatisticCatalog.All.Select(s => new StatisticOption(s.Id, s.Name))).ToArray();
        _statistic.SelectedIndex = 0;
        sections.Children.Add(new Expander { Header = "Счётчик статистики", IsExpanded = true, IsVisible = appId == 1546970, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { _statistic, new TextBlock { Text = "Цель" }, _target } } });
        var addImage = new Button { Content = "+ Добавить скриншоты…" };
        addImage.Click += async (_, _) =>
        {
            if (_selected is null) return;
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Скриншоты руководства", AllowMultiple = true,
                    FileTypeFilter = [new("Изображения") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }] });
                if (_paths.Count + files.Count > 20) throw new InvalidDataException("До 20 скриншотов на достижение.");
                foreach (var file in files)
                {
                    string path = file.TryGetLocalPath() ?? throw new InvalidDataException("Выберите локальный файл.");
                    if (new FileInfo(path).Length > MapPackage.MaxAssetBytes) throw new InvalidDataException("Файл превышает 32 МиБ.");
                    byte[] data = File.ReadAllBytes(path); using var bitmap = LocalImages.Decode(data);
                    string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant();
                    _pending.Add(asset, data); _paths.Add(asset); MarkDirty();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _status.Text = ex.Message; }
            RefreshScreenshots();
        };
        sections.Children.Add(new Expander { Header = "Скриншоты руководства", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { addImage, _screenshots } } });
        var scroll = new ScrollViewer { Content = sections }; Grid.SetRow(scroll, 1); _properties.Children.Add(scroll);
        var discard = new Button { Content = "Сбросить достижение" }; discard.Click += (_, _) =>
        { Fill(); _status.Text = "Несохранённые изменения достижения сброшены. Сохранённые данные не удалены."; };
        _apply.Click += (_, _) => Apply();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _apply, discard } };
        Grid.SetRow(actions, 2); _properties.Children.Add(actions);
        Grid.SetColumn(_properties, 1); Grid.SetRow(_properties, 1); grid.Children.Add(_properties);
        Grid.SetRow(_status, 2); Grid.SetColumnSpan(_status, 2); grid.Children.Add(_status); Content = grid;
        _text.TextChanged += (_, _) => MarkDirty(); _statistic.SelectionChanged += (_, _) => MarkDirty(); _target.ValueChanged += (_, _) => MarkDirty();
        _search.TextChanged += (_, _) => FillList();
        _list.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            MarkDirty();
            if (_dirty) { _filling = true; _list.SelectedItem = _list.Items.OfType<Row>().FirstOrDefault(r => r.Guide.Id == _selected?.Id); _filling = false;
                _status.Text = UnsavedMessage(); return; }
            _selected = (_list.SelectedItem as Row)?.Guide; Fill();
            _status.Text = "Изменения достижения сохраняются в проект карты. Для записи .gstmap используйте Ctrl+S в главном окне.";
        };
        Closing += (_, e) => { MarkDirty(); if (_dirty) { e.Cancel = true; _status.Text = UnsavedMessage(); } };
        Opened += async (_, _) => await LoadSteamIconsAsync();
        Closed += (_, _) =>
        {
            _lifetime.Cancel(); if (_ownsHttp) _http.Dispose();
            ClearImages(); foreach (var icon in _icons.Values) icon.Dispose(); _icons.Clear();
            foreach (var icon in _steamIcons.Values) icon.Bitmap.Dispose(); _steamIcons.Clear();
        };
        FillList();
        _list.SelectedItem = _list.Items.OfType<Row>().FirstOrDefault(r => string.Equals(r.Guide.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        Fill();
        _status.Text = "Нажмите «Сохранить достижение», затем сохраните .gstmap в главном окне. Каталог Steam загружается в меню «Данные».";
    }

    private Bitmap? LocalIcon(MapAchievementGuide guide)
    {
        var project = _session.Project;
        string? path = guide.Icon ?? project?.Document.Markers.FirstOrDefault(m => m.Icon is not null && m.Achievement?.AppId == _appId &&
            string.Equals(m.Achievement.Id, guide.Id, StringComparison.OrdinalIgnoreCase))?.Icon;
        if (path is null || project is null) return null;
        try
        {
            if (!_icons.TryGetValue(path, out var bitmap))
                _icons[path] = bitmap = LocalImages.Decode(project.GetAsset(path), thumbnailWidth: 40);
            return bitmap;
        }
        catch (IOException) { return null; }
    }

    public Task LoadSteamIconsAsync(bool refresh = false)
    {
        if (!_iconLoadTask.IsCompleted || _lifetime.IsCancellationRequested) return _iconLoadTask;
        return _iconLoadTask = LoadSteamIconsCoreAsync(refresh);
    }

    private async Task LoadSteamIconsCoreAsync(bool refresh)
    {
        var guides = _session.Project?.Document.AchievementGuides.Where(g => g.AppId == _appId).ToArray() ?? [];
        var missing = guides.Where(g => LocalIcon(g) is null).ToArray();
        if (missing.Length == 0)
        { _embedIcons.IsEnabled = false; _iconStatus.Text = $"Иконки из карты: {guides.Length}/{guides.Length}. Steam не требуется."; return; }
        if (!refresh && missing.All(g => _steamIcons.ContainsKey(g.Id))) return;
        _reloadIcons.IsEnabled = false;
        _iconStatus.Text = "Загрузка иконок с публичной страницы Steam… Вход и API-ключ не нужны.";
        try
        {
            string catalogPath = Path.Combine(_cacheDirectory, $"achievements-{_appId}.json");
            IReadOnlyList<SteamAchievement>? catalog = null;
            try
            {
                if (File.Exists(catalogPath) && new FileInfo(catalogPath).Length <= 8 * 1024 * 1024)
                {
                    var cached = JsonSerializer.Deserialize<IconCatalog>(File.ReadAllText(catalogPath));
                    if (cached?.AppId == _appId && cached.Achievements is { Count: > 0 and <= 20000 } rows &&
                        rows.All(a => a is not null && !string.IsNullOrWhiteSpace(a.Id) && a.Id.Length <= 160 && a.IsUnlocked is null && a.UnlockedAt is null) &&
                        rows.All(a => a.IconUrl is not null && a.GrayIconUrl is not null) &&
                        rows.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == rows.Count)
                        catalog = rows;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            if (refresh || catalog is null)
            {
                // Keep a validated, account-free catalogue for later offline use.
                try
                {
                    catalog = await SteamCommunityAchievementCatalog.LoadAsync(_http, _appId, _lifetime.Token);
                    if (_lifetime.IsCancellationRequested) return;
                    // Store the normalized schema instead of a whole page, which may contain transient site data.
                    SaveIconCatalog(catalogPath, catalog);
                }
                catch (Exception ex) when (catalog is not null && (ex is SteamCommunityException or HttpRequestException or OperationCanceledException))
                { if (_lifetime.IsCancellationRequested) return; }
            }
            var definitions = catalog!.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            var cache = new SteamImageCache(_http, Path.Combine(_cacheDirectory, "images"));
            using var limit = new SemaphoreSlim(4);
            var icons = await Task.WhenAll(missing.Where(g => !_steamIcons.ContainsKey(g.Id)).DistinctBy(g => g.Id, StringComparer.OrdinalIgnoreCase).Select(async guide =>
            {
                await limit.WaitAsync(_lifetime.Token);
                try
                {
                    if (!definitions.TryGetValue(guide.Id, out var achievement)) return (guide.Id, Data: (byte[]?)null, Extension: ".jpg");
                    var data = await cache.GetAsync(achievement.IconUrl, _lifetime.Token);
                    return (guide.Id, Data: data, Extension: achievement.IconUrl.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg");
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
                { return (guide.Id, Data: (byte[]?)null, Extension: ".jpg"); }
                finally { limit.Release(); }
            }));
            if (_lifetime.IsCancellationRequested) return;
            foreach (var icon in icons.Where(i => i.Data is not null))
            {
                try { _steamIcons[icon.Id] = new(icon.Data!, LocalImages.Decode(icon.Data!, thumbnailWidth: 40), icon.Extension); }
                catch (IOException) { /* A failed image must not hide the other achievements. */ }
            }
            FillList();
            int local = guides.Length - missing.Length, remote = missing.Count(g => _steamIcons.ContainsKey(g.Id));
            _embedIcons.IsEnabled = remote > 0;
            _iconStatus.Text = $"Иконки: {local + remote}/{guides.Length} (из Steam/кэша: {remote})." +
                (remote > 0 ? " Включите их в .gstmap, затем сохраните карту для работы без сети." : "") +
                (local + remote < guides.Length ? " Часть иконок недоступна; можно повторить загрузку." : "");
        }
        catch (Exception ex) when (ex is SteamCommunityException or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            if (!_lifetime.IsCancellationRequested) _iconStatus.Text = "Не удалось загрузить иконки Steam. Локальные иконки и редактирование доступны. " + ex.Message;
        }
        finally { if (!_lifetime.IsCancellationRequested) _reloadIcons.IsEnabled = true; }
    }

    private void SaveIconCatalog(string path, IReadOnlyList<SteamAchievement> catalog)
    {
        string json = JsonSerializer.Serialize(new IconCatalog(_appId, catalog.ToList()));
        try { Directory.CreateDirectory(_cacheDirectory); File.WriteAllText(path, json); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void EmbedSteamIcons()
    {
        try
        {
            var guides = _session.Project?.Document.AchievementGuides.Where(g => g.AppId == _appId && LocalIcon(g) is null && _steamIcons.ContainsKey(g.Id)).ToArray() ?? [];
            if (guides.Length == 0) return;
            _session.Change(p =>
            {
                foreach (var source in guides)
                {
                    var icon = _steamIcons[source.Id];
                    string asset = "assets/" + Guid.NewGuid().ToString("N") + icon.Extension;
                    p.AddAsset(asset, icon.Data);
                    p.Document.AchievementGuides.Single(g => g.AppId == _appId && g.Id == source.Id).Icon = asset;
                }
            });
            if (_selected is not null) _selected = _session.Project!.Document.AchievementGuides.Single(g => g.AppId == _appId && g.Id == _selected.Id);
            _changed(); FillList(); MarkDirty(); _embedIcons.IsEnabled = false;
            _iconStatus.Text = $"В проект карты включено иконок: {guides.Length}. Сохраните .gstmap через Ctrl+S в главном окне. Текст и связи не изменены.";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { _iconStatus.Text = ex.Message; }
    }

    private AchievementStatisticBinding? SelectedStatistic => _appId == 1546970 && _statistic.SelectedItem is StatisticOption { Id.Length: > 0 } option
        ? new(option.Id, _target.Value ?? 0) : null;
    private void MarkDirty()
    {
        if (_filling) return;
        _dirty = _selected is not null && ((_text.Text ?? "") != _selected.Guide ||
            !_paths.SequenceEqual(_selected.Screenshots) ||
            !_missions.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToHashSet(StringComparer.Ordinal)
                .SetEquals(_selected.MissionIds) ||
            (_appId == 1546970 && SelectedStatistic != _selected.Statistic));
        _apply.IsEnabled = _dirty;
    }
    private string UnsavedMessage() => $"В достижении «{_selected?.Title}» есть несохранённые изменения. Нажмите «Сохранить достижение» или «Сбросить достижение», чтобы продолжить.";
    private void FillList()
    {
        string search = _search.Text?.Trim() ?? "";
        _filling = true;
        _list.ItemsSource = _session.Project?.Document.AchievementGuides.Where(g => g.AppId == _appId &&
            (g.Title + " " + g.Id).Contains(search, StringComparison.OrdinalIgnoreCase)).Select(g => new Row(g)).ToArray() ?? [];
        _list.SelectedItem = _list.Items.OfType<Row>().FirstOrDefault(r => r.Guide.Id == _selected?.Id);
        _filling = false;
    }
    private void AddMission(string id, string title, bool selected)
    {
        var box = new CheckBox { Tag = id, Content = title + " · " + id, IsChecked = selected };
        box.IsCheckedChanged += (_, _) => MarkDirty(); _missions.Children.Add(box);
    }
    private void Fill()
    {
        _filling = true; _paths.Clear(); _pending.Clear(); _missions.Children.Clear();
        _properties.IsEnabled = _selected is not null;
        _condition.Text = _selected is null ? "Выберите достижение из каталога карты" : _selected.Title + "\n" + _selected.Description + "\n" + _selected.Id;
        _text.Text = _selected?.Guide ?? "";
        if (_selected is not null)
        {
            _paths.AddRange(_selected.Screenshots);
            if (_appId == 1546970)
                foreach (var mission in Gta3DeMissionCatalog.All) AddMission(mission.Id, mission.Title, _selected.MissionIds.Contains(mission.Id));
            foreach (string id in _selected.MissionIds)
                if (!_missions.Children.OfType<CheckBox>().Any(c => (string)c.Tag! == id)) AddMission(id, id, true);
        }
        var options = _statistic.Items.OfType<StatisticOption>().ToList();
        if (_selected?.Statistic is { } binding && options.All(o => o.Id != binding.StatisticId))
        { options.Add(new(binding.StatisticId, binding.StatisticId)); _statistic.ItemsSource = options; }
        _statistic.SelectedItem = options.First(o => o.Id == (_selected?.Statistic?.StatisticId ?? ""));
        _target.Value = _selected?.Statistic?.Target ?? 20;
        RefreshScreenshots(); _dirty = false; _apply.IsEnabled = false; _filling = false;
    }
    private void ClearImages() { _screenshots.Children.Clear(); foreach (var image in _images) image.Dispose(); _images.Clear(); }
    private void RefreshScreenshots()
    {
        ClearImages();
        foreach (string path in _paths.ToArray())
        {
            var bitmap = LocalImages.Decode(_pending.GetValueOrDefault(path) ?? _session.Project!.GetAsset(path), thumbnailWidth: 450); _images.Add(bitmap);
            var remove = new Button { Content = "Удалить" }; remove.Click += (_, _) => { _paths.Remove(path); MarkDirty(); RefreshScreenshots(); };
            var up = new Button { Content = "↑ Выше" }; up.Click += (_, _) => { int index = _paths.IndexOf(path); if (index > 0) { (_paths[index - 1], _paths[index]) = (_paths[index], _paths[index - 1]); MarkDirty(); RefreshScreenshots(); } };
            _screenshots.Children.Add(new StackPanel { Spacing = 6, Children = { new Image { Source = bitmap, MaxHeight = 180, Stretch = Stretch.Uniform },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { up, remove } } } });
        }
    }
    private void Apply()
    {
        MarkDirty();
        if (_selected is null || !_dirty) return;
        try
        {
            string id = _selected.Id;
            _session.Change(p =>
            {
                var guide = p.Document.AchievementGuides.Single(g => g.AppId == _appId && g.Id == id);
                guide.Guide = _text.Text ?? ""; guide.Screenshots = _paths.ToList();
                guide.MissionIds = _missions.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToList();
                if (_appId == 1546970) guide.Statistic = SelectedStatistic;
                foreach (string path in _paths.Where(_pending.ContainsKey)) p.AddAsset(path, _pending[path]);
            });
            _selected = _session.Project!.Document.AchievementGuides.Single(g => g.AppId == _appId && g.Id == id);
            _dirty = false; _changed(); FillList(); _filling = true; _list.SelectedItem = _list.Items.OfType<Row>().FirstOrDefault(r => r.Guide.Id == id); _filling = false; Fill();
            _status.Text = "Достижение сохранено в проект карты. Для записи .gstmap сохраните карту (Ctrl+S) в главном окне.";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { _status.Text = ex.Message; }
    }
}
