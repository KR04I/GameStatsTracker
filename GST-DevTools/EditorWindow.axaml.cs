using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Net.Http;
using System.Threading;
using GameStatsTracker.Core.Steam;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Templates;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.Input;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Maps.Avalonia;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.DevTools;

public partial class EditorWindow : Window
{
    private readonly EditorSession _session = new();
    private readonly MapView _map = new() { EditorGestures = true, PlacementEnabled = false };
    private readonly MapPreferences _viewport = new();
    private string? _selected;
    private string? _path;
    private GameObjectCatalog? _catalog = Gta3DeObjectCatalog.Create();
    private IReadOnlyList<GameObjectDefinition> _catalogItems = [];
    private bool _formDirty;
    private bool _filling;
    private bool _closingConfirmed;
    private bool _closingPrompt;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _steamAppId = new() { Text = "1546970", PlaceholderText = "Steam App ID, например 409710" };
    private readonly TextBox _steamApiKey = new() { PasswordChar = '●', PlaceholderText = "Steam Web API Key (не сохраняется)" };
    private readonly List<Bitmap> _achievementIcons = [];
    private readonly List<Bitmap> _thumbnails = [];
    private readonly StackPanel _steamSettings = new() { Spacing = 12 };
    private readonly TextBlock _steamStatus = new() { TextWrapping = TextWrapping.Wrap };
    private Window? _steamDialog;
    private AchievementEditorWindow? _guideEditor;
    private int _achievementGeneration;
    private readonly ComboBox _achievementList = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _achievementInfo = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _iconInfo = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBox _achievementSearch = new() { PlaceholderText = "Поиск достижения по названию или ID" };
    private IReadOnlyList<SteamAchievement> _achievementCatalog = [];
    private string? _achievementSignature;
    private sealed record AchievementOption(SteamAchievement Value)
    { public override string ToString() => Value.Title + " · " + Value.Id; }
    private int SteamAppId => int.TryParse(_steamAppId.Text?.Trim(), out int id) && id > 0 ? id : 0;

    public EditorWindow()
    {
        InitializeComponent(); MapHost.Children.Add(_map);
        var categoryTemplate = new FuncDataTemplate<string>((id, _) => new TextBlock
        {
            Text = _session.Project?.Document.Categories.FirstOrDefault(c => c.Id == id) is { } c ? c.Symbol + " " + c.Title : id,
            TextWrapping = TextWrapping.Wrap
        });
        Category.ItemTemplate = MarkerCategory.ItemTemplate = categoryTemplate;
        AddMarkerTools();
        void ToolChanged()
        {
            _map.PlacementEnabled = PlaceTool.IsChecked == true;
            _map.PanOnly = PanTool.IsChecked == true;
            if (_map.PanOnly || _map.PlacementEnabled) EditImages.IsChecked = false;
            UpdateDocumentStatus();
        }
        SelectTool.IsCheckedChanged += (_, _) => ToolChanged();
        PlaceTool.IsCheckedChanged += (_, _) => ToolChanged();
        PanTool.IsCheckedChanged += (_, _) => ToolChanged();
        MarkerSearch.TextChanged += (_, _) => FillMarkerList();
        MarkerFilter.SelectionChanged += (_, _) => FillMarkerList();
        MarkerList.SelectionChanged += (_, _) => Run(() =>
        {
            if (_filling || MarkerList.SelectedItem is not ListBoxItem { Tag: string id }) return;
            if (!CanLeaveForm()) return;
            _selected = id; FillMarker(); FillMarkerList(); _map.Select(id);
            if (_session.Project?.Document.Markers.FirstOrDefault(m => m.Id == id) is { } marker) _map.FocusMarker(marker);
        });
        _map.ViewportChanged += UpdateDocumentStatus;
        AddHandler(KeyDownEvent, Shortcut, RoutingStrategies.Bubble);
        EditImages.IsCheckedChanged += (_, _) => Run(() =>
        {
            _map.ImageEditing = EditImages.IsChecked == true;
            if (_map.ImageEditing) SelectTool.IsChecked = true;
            if (_map.ImageEditing && _session.Project is { Document.ImageLayers.Count: 0 })
            { if (!CanLeaveForm()) return; _session.Change(EnsureImageLayers); Refresh(); }
            _map.Refresh();
        });
        ImageList.SelectionChanged += (_, _) => _map.SelectImage((ImageList.SelectedItem as MapImageLayer)?.Id);
        _map.ImageSelected += id => ImageList.SelectedItem = _session.Project?.Document.ImageLayers.FirstOrDefault(l => l.Id == id);
        _map.ImageMoved += (id, u, v) => Run(() =>
        {
            if (!CanLeaveForm()) return;
            _session.Change(p => { var layer = p.Document.ImageLayers.Single(l => l.Id == id); layer.U = u; layer.V = v; });
            Refresh();
        });
        _map.PlacementRequested += (u, v) => Run(() =>
        {
            if (!CanLeaveForm()) return;
            var category = Category.SelectedItem as string;
            if (category is null) throw new InvalidOperationException("Создайте и выберите категорию.");
            var marker = new MapMarker { U = u, V = v, CategoryId = category };
            _session.Change(p => p.Document.Markers.Add(marker));
            _selected = marker.Id; Refresh();
        });
        _map.MarkerClicked += marker => Run(() => { if (CanLeaveForm()) { _selected = marker.Id; FillMarker(); FillMarkerList(); _map.Select(_selected); } });
        _map.MarkerMoved += (marker, u, v) => Run(() =>
        {
            if (!CanLeaveForm()) return;
            _session.Change(p => { var m = p.Document.Markers.Single(m => m.Id == marker.Id); m.U = u; m.V = v; });
            _selected = marker.Id; Refresh();
        });
        foreach (var box in new[] { GameId, MapId, MapTitle, MarkerTitle, MarkerDescription, BindingKind, BindingId })
            box.TextChanged += (_, _) => { if (!_filling) { _formDirty = true; UpdateDocumentStatus(); } };
        GameId.TextChanged += (_, _) =>
        {
            if (_filling || _catalog?.GameId == GameId.Text?.Trim()) return;
            _catalog = BuiltInCatalog(GameId.Text?.Trim() ?? "");
            _steamAppId.Text = GameId.Text?.Trim() switch { "gta3-de" => "1546970", "bioshock-legacy" => "409710", _ => "" };
            FillCatalog();
        };
        CatalogSearch.TextChanged += (_, _) => { if (!_filling) FillCatalog(); };
        MarkerCategory.SelectionChanged += (_, _) => { if (!_filling) { _formDirty = true; UpdateDocumentStatus(); } };
        Closing += OnClosing;
        Closed += (_, _) => { _lifetime.Cancel(); _http.Dispose(); _map.Dispose(); ClearThumbnails(); foreach (var icon in _achievementIcons) icon.Dispose(); };
        FillCatalog();
        FillMarker(); UpdateDocumentStatus();
        SetMessage("Импортируйте карту: PNG, JPEG или WebP. Иконки сохраняются внутри .gstmap; Steam используется только по запросу.");
    }

    private void AddMarkerTools()
    {
        _achievementList.ItemTemplate = new FuncDataTemplate<AchievementOption>((option, scope) =>
        {
            var image = new Image { Width = 32, Height = 32 };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { image,
                new TextBlock { Text = option?.ToString(), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center } } };
            var local = _session.Project?.Document.AchievementGuides.FirstOrDefault(g => g.AppId == SteamAppId && string.Equals(g.Id, option?.Value.Id, StringComparison.OrdinalIgnoreCase))?.Icon;
            if (local is not null)
            {
                var bitmap = LocalImages.Decode(_session.Project!.GetAsset(local), thumbnailWidth: 32);
                _achievementIcons.Add(bitmap); image.Source = bitmap;
            }
            else if (option is not null && option.Value.IconUrl.Length > 0) _ = LoadAchievementIconAsync(image, option.Value.IconUrl);
            return row;
        });
        _steamAppId.TextChanged += (_, _) =>
        {
            _achievementGeneration++;
            _achievementSignature = null; _achievementCatalog = [];
            _achievementList.ItemsSource = null; _achievementList.Tag = null;
            FillSavedAchievements();
        };
        _achievementSearch.TextChanged += (_, _) => FilterAchievements();
        AppearanceTools.Children.Add(_iconInfo);
        void Button(StackPanel target, string title, Func<Task> action)
        {
            var button = new Button { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try { await RunAsync(action); }
                finally { button.IsEnabled = true; }
            };
            target.Children.Add(button);
        }
        Button(AppearanceTools, "Выбрать картинку маркера…", async () =>
        {
            CanLeaveForm();
            string id = _selected ?? throw new InvalidOperationException("Выберите маркер.");
            string? path = await PickOpen("Иконка маркера", image: true);
            if (path is null) return;
            var bytes = ReadImage(path);
            string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant();
            _session.Change(p => { p.AddAsset(asset, bytes); p.Document.Markers.Single(m => m.Id == id).Icon = asset; }); Refresh();
        });
        Button(AppearanceTools, "Убрать картинку", () =>
        {
            CanLeaveForm(); if (_selected is null) throw new InvalidOperationException("Выберите маркер.");
            _session.Change(p => p.Document.Markers.Single(m => m.Id == _selected).Icon = null); Refresh();
            return Task.CompletedTask;
        });
        _steamSettings.Children.Add(_steamAppId);
        _steamSettings.Children.Add(_steamApiKey);
        _steamSettings.Children.Add(new TextBlock { Text = "Каталог по App ID: нужен Steam Web API Key со steamcommunity.com/dev/apikey. Профиль игрока не нужен; ключ не записывается в карту.", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        Button(_steamSettings, "Загрузить достижения игры из Steam", async () =>
        {
            int appId = SteamAppId;
            if (appId == 0) throw new InvalidOperationException("Введите Steam App ID игры, например 409710.");
            CanLeaveForm();
            var requestedProject = _session.Project ?? throw new InvalidOperationException("Сначала откройте карту.");
            int? expected = requestedProject.Document.GameId switch { "gta3-de" => 1546970, "bioshock-legacy" => 409710, _ => null };
            if (expected is not null && expected != appId) throw new InvalidOperationException("App ID не соответствует игре карты.");
            int generation = ++_achievementGeneration;
            SetMessage("Загрузка достижений Steam…");
            var result = await new SteamAchievementCatalog(_http).LoadAsync(appId, _steamApiKey.Text?.Trim() ?? "", _lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            if (SteamAppId != appId || generation != _achievementGeneration) return;
            var cache = new SteamImageCache(_http, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GST-DevTools", "SteamCache", "images"));
            using var limit = new SemaphoreSlim(4);
            var icons = await Task.WhenAll(result.Select(async achievement =>
            {
                await limit.WaitAsync(_lifetime.Token);
                try
                {
                    var data = await cache.GetAsync(achievement.IconUrl, _lifetime.Token);
                    if (data is not null) { using var image = LocalImages.Decode(data); }
                    return (achievement.Id, Data: data, Extension: new Uri(achievement.IconUrl).AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg");
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or ArgumentException or InvalidOperationException)
                { return (achievement.Id, Data: (byte[]?)null, Extension: ".jpg"); }
                finally { limit.Release(); }
            }));
            if (_lifetime.IsCancellationRequested || generation != _achievementGeneration) return;
            if (!ReferenceEquals(requestedProject, _session.Project)) throw new InvalidOperationException("Карта изменилась во время загрузки. Повторите запрос.");
            _session.Change(p =>
            {
                foreach (var achievement in result)
                {
                    var guide = p.Document.AchievementGuides.FirstOrDefault(g => g.AppId == appId && string.Equals(g.Id, achievement.Id, StringComparison.OrdinalIgnoreCase));
                    if (guide is null) p.Document.AchievementGuides.Add(guide = new() { AppId = appId, Id = achievement.Id });
                    guide.Title = achievement.Title; guide.Description = achievement.Description;
                    var icon = icons.First(i => i.Id == achievement.Id);
                    if (icon.Data is not null)
                    {
                        string asset = "assets/" + Guid.NewGuid().ToString("N") + icon.Extension;
                        p.AddAsset(asset, icon.Data); guide.Icon = asset;
                    }
                }
            });
            _achievementCatalog = result; _achievementSignature = null;
            Refresh();
            SetMessage($"Загружено {result.Count} достижений; локальных иконок: {icons.Count(i => i.Data is not null)}. Личный прогресс не запрашивается.");
            _steamDialog?.Close();
        });
        _steamSettings.Children.Add(_steamStatus);
        Button(AchievementTools, "Каталог Steam / загрузить…", () => { SteamCatalogClick(null, new()); return Task.CompletedTask; });
        AchievementTools.Children.Add(_achievementInfo);
        AchievementTools.Children.Add(_achievementSearch);
        AchievementTools.Children.Add(_achievementList);
        Button(AchievementTools, "Привязать выбранное достижение", () =>
        {
            CanLeaveForm();
            if (_selected is null) throw new InvalidOperationException("Выберите маркер.");
            if (_achievementList.SelectedItem is not AchievementOption option || _achievementList.Tag is not int appId || appId != SteamAppId)
                throw new InvalidOperationException("Загрузите и выберите достижение этой игры.");
            _session.Change(p =>
            {
                var marker = p.Document.Markers.Single(m => m.Id == _selected);
                marker.Achievement = new(appId, option.Value.Id, option.Value.Title) { Description = option.Value.Description };
                if (marker.Title == "Новый маркер") marker.Title = option.Value.Title;
            }); Refresh(); return Task.CompletedTask;
        });
        Button(AchievementTools, "Убрать привязку достижения", () =>
        {
            CanLeaveForm(); if (_selected is null) throw new InvalidOperationException("Выберите маркер.");
            _session.Change(p => p.Document.Markers.Single(m => m.Id == _selected).Achievement = null); Refresh();
            return Task.CompletedTask;
        });
        Button(AppearanceTools, "Использовать иконку выбранного достижения", async () =>
        {
            CanLeaveForm();
            string id = _selected ?? throw new InvalidOperationException("Выберите маркер.");
            var project = _session.Project!;
            if (_achievementList.SelectedItem is not AchievementOption option || _achievementList.Tag is not int appId || appId != SteamAppId)
                throw new InvalidOperationException("Загрузите и выберите достижение этой игры.");
            var existingIcon = project.Document.AchievementGuides.FirstOrDefault(g => g.AppId == appId && string.Equals(g.Id, option.Value.Id, StringComparison.OrdinalIgnoreCase))?.Icon;
            if (existingIcon is not null)
            {
                _session.Change(p => p.Document.Markers.Single(m => m.Id == id).Icon = existingIcon); Refresh(); return;
            }
            var cache = new SteamImageCache(_http, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker", "SteamCache", "images"));
            var bytes = await cache.GetAsync(option.Value.IconUrl, _lifetime.Token)
                ?? throw new InvalidDataException("Не удалось загрузить иконку достижения.");
            if (_lifetime.IsCancellationRequested) return;
            if (!ReferenceEquals(project, _session.Project)) throw new InvalidOperationException("Карта изменилась во время загрузки. Повторите действие.");
            using var bitmap = LocalImages.Decode(bytes);
            string extension = new Uri(option.Value.IconUrl).AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
            string asset = "assets/" + Guid.NewGuid().ToString("N") + extension;
            _session.Change(p =>
            {
                p.AddAsset(asset, bytes); p.Document.Markers.Single(m => m.Id == id).Icon = asset;
                var guide = p.Document.AchievementGuides.FirstOrDefault(g => g.AppId == appId && string.Equals(g.Id, option.Value.Id, StringComparison.OrdinalIgnoreCase));
                if (guide is not null) guide.Icon = asset;
            }); Refresh();
        });
    }

    private async Task LoadAchievementIconAsync(Image image, string url)
    {
        try
        {
            var cache = new SteamImageCache(_http, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker", "SteamCache", "images"));
            var bytes = await cache.GetAsync(url, _lifetime.Token);
            if (_lifetime.IsCancellationRequested || bytes is null) return;
            using var stream = new MemoryStream(bytes);
            var bitmap = Bitmap.DecodeToWidth(stream, 32);
            _achievementIcons.Add(bitmap); image.Source = bitmap;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ArgumentException or OperationCanceledException or InvalidOperationException)
        { /* Keep the achievement selectable even if its icon is unavailable. */ }
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        { SetMessage(ex.Message); }
    }
    private async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or JsonException or HttpRequestException or SteamCommunityException or OperationCanceledException)
        { SetMessage(ex.Message); }
    }
    private void SetMessage(string text) { Message.Text = text; _steamStatus.Text = text; }

    // Explicitly refuse silent loss of property edits when selecting/dragging another marker.
    private bool CanLeaveForm()
    {
        if (!_formDirty) return true;
        return ApplyForm();
    }
    private bool ApplyForm()
    {
        if (_session.Project is null) return true;
        if (!_formDirty) return true;
        string gameId = GameId.Text?.Trim() ?? "";
        string mapId = MapId.Text?.Trim() ?? "";
        string title = MapTitle.Text?.Trim() ?? "";
        string kind = BindingKind.Text?.Trim() ?? "";
        string id = BindingId.Text?.Trim() ?? "";
        if (_selected is not null && (string.IsNullOrEmpty(kind) != string.IsNullOrEmpty(id)))
            throw new InvalidDataException("Для привязки нужны и тип, и ID. Для справочного маркера очистите оба поля.");
        _session.Change(p =>
        {
            p.Document.GameId = gameId; p.Document.MapId = mapId; p.Document.Title = title;
            if (_selected is not null && p.Document.Markers.FirstOrDefault(m => m.Id == _selected) is { } marker)
            {
                marker.Title = MarkerTitle.Text?.Trim() ?? "";
                marker.Description = MarkerDescription.Text ?? "";
                marker.CategoryId = MarkerCategory.SelectedItem as string ?? "";
                int version = marker.Binding is { } old && old.Kind == kind && old.ObjectId == id ? old.CatalogVersion : 1;
                var definition = _catalog?.GameId == gameId ? _catalog.Objects.FirstOrDefault(o => o.Kind == kind && o.ObjectId == id) : null;
                var previous = marker.Binding;
                marker.Binding = string.IsNullOrEmpty(kind) ? null : new(kind, id, _catalog?.GameId == gameId ? _catalog.Version : version)
                {
                    Title = definition?.Title ?? (previous?.Kind == kind && previous.ObjectId == id ? previous.Title : null),
                    Members = definition?.Members?.Select(m => new BoundMapObject(m.Kind, m.ObjectId, m.Title)).ToList()
                        ?? (previous?.Kind == kind && previous.ObjectId == id ? previous.Members : null)
                };
            }
        });
        if (_catalog?.GameId != gameId) _catalog = BuiltInCatalog(gameId);
        _formDirty = false; FillCatalog(); Refresh(); return true;
    }

    private void Refresh()
    {
        if (_session.Project is not { } project) return;
        _filling = true;
        GameId.Text = project.Document.GameId; MapId.Text = project.Document.MapId; MapTitle.Text = project.Document.Title;
        var categories = project.Document.Categories.Select(c => c.Id).ToArray();
        string? previous = Category.SelectedItem as string;
        Category.ItemsSource = categories;
        Category.SelectedItem = categories.Contains(previous) ? previous : categories.FirstOrDefault();
        _map.SetProject(project, _viewport); _map.Select(_selected);
        string? selectedImage = (ImageList.SelectedItem as MapImageLayer)?.Id;
        ImageList.ItemsSource = project.Document.ImageLayers;
        ImageList.SelectedItem = project.Document.ImageLayers.FirstOrDefault(l => l.Id == selectedImage) ?? project.Document.ImageLayers.LastOrDefault();
        _filling = false;
        FillMarker();
        FillMarkerList(); FillSavedAchievements(); UpdateDocumentStatus();
        Title = $"{(_session.IsDirty ? "* " : "")}GST-DevTools — {project.Document.Title}";
    }

    private void FillMarker()
    {
        _filling = true;
        var marker = _session.Project?.Document.Markers.FirstOrDefault(m => m.Id == _selected);
        MarkerHint.Text = marker is null ? "Выберите маркер или инструмент «+ Маркер»" : $"ID: {marker.Id}";
        MarkerPosition.Text = marker is null ? "" : $"Координаты: {marker.U:0.0000}; {marker.V:0.0000}";
        MarkerProperties.IsEnabled = DeleteButton.IsEnabled = marker is not null;
        MarkerTitle.Text = marker?.Title ?? ""; MarkerDescription.Text = marker?.Description ?? "";
        MarkerCategory.ItemsSource = _session.Project?.Document.Categories.Select(c => c.Id).ToArray();
        MarkerCategory.SelectedItem = marker?.CategoryId;
        BindingKind.Text = marker?.Binding?.Kind ?? ""; BindingId.Text = marker?.Binding?.ObjectId ?? "";
        _achievementInfo.Text = marker?.Achievement is { } achievement ? $"Steam {achievement.AppId}: {achievement.Title} [{achievement.Id}]" : "Достижение не привязано";
        _iconInfo.Text = marker?.Icon is { } icon ? "Иконка: " + Path.GetFileName(icon) : "Обычный маркер";
        CatalogObjects.SelectedIndex = -1;
        ClearThumbnails();
        var rows = new List<Control>();
        if (marker?.Icon is { } markerIcon)
        {
            var preview = LocalImages.Decode(_session.Project!.GetAsset(markerIcon), thumbnailWidth: 64); _thumbnails.Add(preview);
            MarkerIconPreview.Source = preview;
        }
        else MarkerIconPreview.Source = null;
        if (marker is not null)
            foreach (string path in marker.Screenshots)
            {
                var bitmap = LocalImages.Decode(_session.Project!.GetAsset(path), thumbnailWidth: 300); _thumbnails.Add(bitmap);
                var image = new Image { Source = bitmap, MaxHeight = 150, Stretch = Stretch.Uniform };
                var button = new Button { Content = "Удалить скриншот" };
                button.Click += (_, _) => Run(() =>
                {
                    if (!CanLeaveForm()) return;
                    _session.Change(p => p.Document.Markers.Single(m => m.Id == marker.Id).Screenshots.Remove(path)); Refresh();
                });
                rows.Add(new StackPanel { Spacing = 6, Children = { image, button } });
            }
        Screenshots.ItemsSource = rows;
        _formDirty = false; _filling = false; UpdateDocumentStatus();
    }
    private static GameObjectCatalog? BuiltInCatalog(string gameId) => gameId switch
    {
        "gta3-de" => Gta3DeObjectCatalog.Create(),
        BioShockGame.Id => BioShockGame.CreateCatalog(),
        _ => null
    };

    private void FillCatalog()
    {
        _filling = true;
        string search = CatalogSearch.Text?.Trim() ?? "";
        _catalogItems = _catalog?.Objects.Where(o => string.IsNullOrEmpty(search) ||
            o.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            o.ObjectId.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
        CatalogObjects.ItemsSource = _catalogItems.Select(o => $"{o.Title} [{o.Kind}/{o.ObjectId}]").ToArray();
        CatalogObjects.SelectedIndex = -1; _filling = false;
    }
    private void CatalogSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_filling || _catalog is null || CatalogObjects.SelectedIndex < 0 || _selected is null) return;
        var item = _catalogItems[CatalogObjects.SelectedIndex];
        BindingKind.Text = item.Kind; BindingId.Text = item.ObjectId;
        if (MarkerTitle.Text == "Новый маркер") MarkerTitle.Text = item.Title;
    }

    private async Task<string?> PickOpen(string title, bool image = false, bool catalog = false)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false, FileTypeFilter = [new FilePickerFileType(image ? "Изображения" : catalog ? "Каталог" : "Карта")
            { Patterns = image ? ["*.png", "*.jpg", "*.jpeg", "*.webp"] : catalog ? ["*.json"] : ["*.gstmap"] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
    private static byte[] ReadImage(string path)
    {
        if (new FileInfo(path).Length > MapPackage.MaxAssetBytes) throw new InvalidDataException("Файл изображения превышает 32 МиБ.");
        var data = File.ReadAllBytes(path);
        using var bitmap = LocalImages.Decode(data);
        return data;
    }
    private async void ImportImageClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!CanLeaveForm()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Добавить изображения на полотно", AllowMultiple = true,
            FileTypeFilter = [new("Изображения") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }]
        });
        if (files.Count == 0) return;
        var images = files.Select(f => f.TryGetLocalPath() ?? throw new InvalidDataException("Нужен локальный файл."))
            .Select(path => (Path: path, Data: ReadImage(path))).ToArray();
        if ((_session.Project is null ? 0 : Math.Max(1, _session.Project.Document.ImageLayers.Count)) + images.Length > 100)
            throw new InvalidDataException("Допускается не более 100 изображений.");
        if (_session.Project is null)
        {
            string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(images[0].Path).ToLowerInvariant();
            var document = new MapDocument { GameId = GameId.Text ?? "gta3-de", MapId = MapId.Text ?? "liberty-city",
                Title = MapTitle.Text ?? "Новая карта", BaseImage = asset,
                Categories = [new() { Id = "hidden-packages", Title = "Спрятанные пакеты", Symbol = "◆" }] };
            _session.Open(new(document, new() { [asset] = images[0].Data }));
            _session.Change(_ => { }); // new unsaved project
            images = images.Skip(1).ToArray();
        }
        _session.Change(p =>
        {
            EnsureImageLayers(p);
            using var basis = LocalImages.Decode(p.GetAsset(p.Document.BaseImage));
            foreach (var image in images)
            {
                string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(image.Path).ToLowerInvariant();
                using var bitmap = LocalImages.Decode(image.Data);
                p.AddAsset(asset, image.Data);
                p.Document.ImageLayers.Add(new() { Asset = asset, Title = Path.GetFileName(image.Path),
                    U = p.Document.ImageLayers.Max(l => l.U + l.Width) + 0.02,
                    Width = (double)bitmap.PixelSize.Width / basis.PixelSize.Width,
                    Height = (double)bitmap.PixelSize.Height / basis.PixelSize.Height });
            }
        });
        EditImages.IsChecked = true; Refresh(); _map.Fit();
    });
    private static void EnsureImageLayers(MapProject project)
    {
        if (project.Document.ImageLayers.Count == 0)
            project.Document.ImageLayers.Add(new() { Asset = project.Document.BaseImage, Title = "Исходная подложка" });
    }
    private void FitImagesClick(object? sender, RoutedEventArgs e) => _map.Fit();
    private void RaiseImageClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        if (!CanLeaveForm() || ImageList.SelectedItem is not MapImageLayer selected) return;
        _session.Change(p => { var layer = p.Document.ImageLayers.Single(l => l.Id == selected.Id); p.Document.ImageLayers.Remove(layer); p.Document.ImageLayers.Add(layer); }); Refresh();
    });
    private void DeleteImageClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        if (!CanLeaveForm() || ImageList.SelectedItem is not MapImageLayer selected) return;
        if (_session.Project!.Document.ImageLayers.Count == 1) throw new InvalidOperationException("Последнее изображение удалить нельзя.");
        _session.Change(p => p.Document.ImageLayers.RemoveAll(l => l.Id == selected.Id)); Refresh();
    });
    private async void OpenClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await ConfirmDiscard()) return;
        string? path = await PickOpen("Открыть карту"); if (path is null) return;
        OpenProject(MapPackage.Load(path), path);
    });
    public void OpenProject(MapProject project, string? path = null)
    {
        using var image = LocalImages.Decode(project.GetAsset(project.Document.BaseImage));
        _session.Open(project); _path = path; _selected = null; _formDirty = false;
        _achievementSignature = null; _achievementCatalog = [];
        _achievementList.ItemsSource = null; _achievementList.Tag = null;
        _steamAppId.Text = project.Document.GameId switch { "gta3-de" => "1546970", "bioshock-legacy" => "409710", _ =>
            (project.Document.AchievementGuides.FirstOrDefault()?.AppId ?? project.Document.Markers.FirstOrDefault(m => m.Achievement is not null)?.Achievement?.AppId)?.ToString() ?? "" };
        _catalog = BuiltInCatalog(project.Document.GameId);
        FillCatalog(); _viewport.Zoom = 1; _viewport.CenterU = _viewport.CenterV = 0.5; Refresh(); _map.Fit();
    }
    private async void SaveClick(object? sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync());
    private async void SaveAsClick(object? sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(true));
    private async void PublishClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        CanLeaveForm();
        ValidateProject();
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Папка приложения GameStatsTracker (будет создана BundledMaps)", AllowMultiple = false
        });
        string? directory = folders.FirstOrDefault()?.TryGetLocalPath();
        if (directory is null) return;
        var project = _session.Project!;
        var published = await Task.Run(() => new BundledMapCatalog(directory).Publish(project));
        SetMessage($"Карта опубликована: {published.Path}. Перезапустите GameStatsTracker, чтобы загрузить пакет. Рабочий файл не изменён.");
    });
    private async Task SaveAsync(bool saveAs = false)
    {
        CanLeaveForm();
        var project = _session.Project ?? throw new InvalidOperationException("Сначала импортируйте изображение.");
        ValidateProject();
        if (!saveAs && _path is not null)
        {
            await Task.Run(() => MapPackage.Save(_path, project));
            _session.MarkSaved(project); UpdateDocumentStatus(); SetMessage("Карта сохранена: " + _path); return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт готовой карты", SuggestedFileName = Path.GetFileName(_path ?? project.Document.MapId + ".gstmap"),
            DefaultExtension = "gstmap", FileTypeChoices = [new FilePickerFileType("Карта GameStatsTracker") { Patterns = ["*.gstmap"] }]
        });
        string? path = file?.TryGetLocalPath(); if (path is null) return;
        await Task.Run(() => MapPackage.Save(path, project));
        _path = path; _session.MarkSaved(project); UpdateDocumentStatus(); SetMessage("Карта сохранена. Этот пакет можно поставить вместе с трекером.");
    }
    private void ValidateProject()
    {
        var project = _session.Project ?? throw new InvalidOperationException("Нет карты.");
        MapValidation.Validate(project);
        if (_catalog?.GameId == project.Document.GameId)
        {
            var errors = MapValidation.CheckCatalog(project.Document, _catalog, CompleteCatalog.IsChecked == true);
            if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors.Take(8)) + (errors.Count > 8 ? $"\n… всего {errors.Count}" : ""));
        }
        else if (CompleteCatalog.IsChecked == true) throw new InvalidDataException("Загрузите каталог этой игры для проверки полноты.");
    }
    private void ValidateClick(object? sender, RoutedEventArgs e) => Run(() => { CanLeaveForm(); ValidateProject(); SetMessage("Проверка пройдена."); });
    private void ApplyMarkerClick(object? sender, RoutedEventArgs e) => Run(() => { ApplyForm(); });
    private void DiscardFieldsClick(object? sender, RoutedEventArgs e) => Run(() => { _formDirty = false; Refresh(); SetMessage("Изменения полей отменены. Для отмены операций с изображениями используйте ↶."); });
    private void DuplicateMarkerClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        CanLeaveForm();
        if (_selected is null || _session.Project is null) return;
        var copy = _session.Project.Clone().Document.Markers.Single(m => m.Id == _selected);
        copy.Id = Guid.NewGuid().ToString(); copy.Title += " (копия)";
        copy.U = Math.Clamp(copy.U + .02, 0, 1); copy.V = Math.Clamp(copy.V + .02, 0, 1);
        copy.Binding = null; // Object bindings are unique; the copy needs an explicit new object.
        _session.Change(p => p.Document.Markers.Add(copy)); _selected = copy.Id; Refresh();
    });
    private void DeleteMarkerClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        if (_selected is null) return;
        CanLeaveForm();
        _session.Change(p => p.Document.Markers.RemoveAll(m => m.Id == _selected)); _selected = null; Refresh();
    });
    private void UndoClick(object? sender, RoutedEventArgs e) => Run(() => { CanLeaveForm(); _session.Undo(); Refresh(); });
    private void RedoClick(object? sender, RoutedEventArgs e) => Run(() => { CanLeaveForm(); _session.Redo(); Refresh(); });
    private async void AddScreenshotClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        CanLeaveForm(); if (_selected is null) throw new InvalidOperationException("Выберите маркер.");
        string? path = await PickOpen("Скриншот маркера", image: true); if (path is null) return;
        byte[] data = ReadImage(path); string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant();
        _session.Change(p => { p.AddAsset(asset, data); p.Document.Markers.Single(m => m.Id == _selected).Screenshots.Add(asset); }); Refresh();
    });
    private async void NewClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await ConfirmDiscard()) return;
        // Keep the existing document until a replacement image is successfully chosen.
        string? path = await PickOpen("Изображение новой карты", image: true); if (path is null) return;
        byte[] data = ReadImage(path); string asset = "assets/base" + Path.GetExtension(path).ToLowerInvariant();
        _session.Open(new(new MapDocument { BaseImage = asset,
            Categories = [new() { Id = "hidden-packages", Title = "Спрятанные пакеты", Symbol = "◆" }] }, new() { [asset] = data }));
        _session.Change(_ => { }); _path = _selected = null; _formDirty = false;
        _achievementSignature = null; _achievementCatalog = [];
        _achievementList.ItemsSource = null; _achievementList.Tag = null;
        _steamAppId.Text = "1546970";
        _catalog = Gta3DeObjectCatalog.Create(); FillCatalog();
        if (EditImages.IsChecked == true) _session.Change(EnsureImageLayers);
        Refresh(); _map.Fit();
    });
    private async void LoadCatalogClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        CanLeaveForm(); string? path = await PickOpen("Каталог объектов синхронизации", catalog: true); if (path is null) return;
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Каталог слишком большой.");
        var catalog = JsonSerializer.Deserialize<GameObjectCatalog>(File.ReadAllText(path), MapJson.Options)
            ?? throw new InvalidDataException("Пустой каталог.");
        if (catalog.GameId != GameId.Text || catalog.Version < 1 || catalog.Objects is null || catalog.Objects.Count > 20000 ||
            catalog.Objects.Any(o => o is null || string.IsNullOrWhiteSpace(o.Kind) || string.IsNullOrWhiteSpace(o.ObjectId) || string.IsNullOrWhiteSpace(o.Title)) ||
            catalog.Objects.Select(o => new GameObjectKey(o.Kind, o.ObjectId)).Distinct().Count() != catalog.Objects.Count)
            throw new InvalidDataException("Каталог не соответствует игре, содержит дубликаты или некорректные объекты.");
        _catalog = catalog; FillCatalog(); SetMessage($"Загружен каталог: {catalog.Objects.Count} объектов.");
    });

    private async Task<bool> ConfirmDiscard()
    {
        if (!_session.IsDirty && !_formDirty) return true;
        var dialog = new Window { Title = "Несохранённые изменения", Width = 430, Height = 180, CanResize = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var yes = new Button { Content = "Отбросить изменения" }; var no = new Button { Content = "Отмена" };
        yes.Click += (_, _) => dialog.Close(true); no.Click += (_, _) => dialog.Close(false);
        buttons.Children.Add(yes); buttons.Children.Add(no);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 20,
            Children = { new TextBlock { Text = "Карта изменена. Продолжить без сохранения?", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap }, buttons } };
        return await dialog.ShowDialog<bool>(this);
    }
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closingConfirmed || (!_session.IsDirty && !_formDirty)) return;
        e.Cancel = true; if (_closingPrompt) return;
        _closingPrompt = true;
        try { if (await ConfirmDiscard()) { _closingConfirmed = true; Close(); } }
        finally { _closingPrompt = false; }
    }

    private async void AddCategoryClick(object? sender, RoutedEventArgs e) => await EditCategoryAsync(false);
    private async void EditCategoryClick(object? sender, RoutedEventArgs e) => await EditCategoryAsync(true);
    private async Task EditCategoryAsync(bool edit) => await RunAsync(async () =>
    {
        CanLeaveForm(); var project = _session.Project ?? throw new InvalidOperationException("Сначала импортируйте изображение.");
        var current = edit ? project.Document.Categories.FirstOrDefault(c => c.Id == Category.SelectedItem as string) : null;
        if (edit && current is null) return;
        var id = new TextBox { Text = current?.Id ?? "category-" + (project.Document.Categories.Count + 1), PlaceholderText = "ID", IsReadOnly = edit };
        var title = new TextBox { Text = current?.Title ?? "Новая категория", PlaceholderText = "Название" };
        var color = new TextBox { Text = current?.Color ?? "#E6A15C", PlaceholderText = "#RRGGBB" };
        var symbol = new TextBox { Text = current?.Symbol ?? "◆", PlaceholderText = "Символ" };
        var dialog = new Window { Title = "Категория", Width = 380, Height = 370 };
        var save = new Button { Content = "Применить" }; save.Click += (_, _) => dialog.Close(true);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { id, title, color, symbol, save } };
        if (!await dialog.ShowDialog<bool>(this)) return;
        _session.Change(p =>
        {
            var category = edit ? p.Document.Categories.Single(c => c.Id == current!.Id) : new MapCategory();
            category.Id = id.Text ?? ""; category.Title = title.Text ?? ""; category.Color = color.Text ?? ""; category.Symbol = symbol.Text ?? "";
            if (!edit) p.Document.Categories.Add(category);
        }); Refresh();
    });
    private void DeleteCategoryClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        CanLeaveForm(); string? id = Category.SelectedItem as string; if (id is null) return;
        if (_session.Project!.Document.Markers.Any(m => m.CategoryId == id)) throw new InvalidOperationException("Сначала переместите или удалите маркеры этой категории.");
        _session.Change(p => p.Document.Categories.RemoveAll(c => c.Id == id)); Refresh();
    });
    private void PreviewClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        CanLeaveForm(); ValidateProject(); var project = _session.Project!.Clone();
        var view = new MapView(); view.SetProject(project);
        var window = new Window { Title = "Предпросмотр пользователя (не влияет на игру)", Width = 1000, Height = 760 };
        var state = new ComboBox { ItemsSource = new[] { "Без синхронизации Steam", "Не получено / не выполнено", "Получено / выполнено" }, SelectedIndex = 0, Margin = new Thickness(10) };
        void State()
        {
            var objects = project.Document.Markers.SelectMany(m => MarkerState.Details(project.Document, m, null))
                .Select(d => new GameObjectKey(d.Object.Kind, d.Object.ObjectId)).Distinct().ToDictionary(
                key => key,
                 _ => state.SelectedIndex == 2 ? GameObjectStatus.Completed : state.SelectedIndex == 1 ? GameObjectStatus.Available : GameObjectStatus.Unknown);
            view.SetState(GameStateSnapshot.Create(project.Document.GameId, "preview", "Тест редактора", StatisticsAvailability.Ready, "Тест", objects));
            view.SetAchievements(project.Document.Markers.Where(m => m.Achievement is not null)
                .Select(m => m.Achievement!).DistinctBy(a => (a.AppId, a.Id))
                .ToDictionary(a => (a.AppId, a.Id), _ => state.SelectedIndex == 0 ? (bool?)null : state.SelectedIndex == 2));
        }
        state.SelectionChanged += (_, _) => State(); State();
        view.MarkerClicked += m =>
        {
            var shown = project.Clone().Document.Markers.Single(marker => marker.Id == m.Id);
            if (m.Achievement is { } a)
            {
                var guide = project.Document.AchievementGuides.FirstOrDefault(g => g.AppId == a.AppId && string.Equals(g.Id, a.Id, StringComparison.OrdinalIgnoreCase));
                shown.Title = a.Title;
                shown.Description = a.Description + "\n\n" + (guide?.Guide ?? "") + "\n\n" + m.Description;
                shown.Screenshots = (guide?.Screenshots ?? []).Concat(m.Screenshots).Distinct().ToList();
            }
            var card = new MarkerDetailsWindow(project, shown, state.SelectedIndex switch { 2 => "Получено (тест)", 1 => "Не получено (тест)", _ => "Достижения не синхронизированы (тест)" });
            var objects = MarkerState.Details(project.Document, m, null).Select(d => KeyValuePair.Create(
                new GameObjectKey(d.Object.Kind, d.Object.ObjectId), state.SelectedIndex == 2 ? GameObjectStatus.Completed : state.SelectedIndex == 1 ? GameObjectStatus.Available : GameObjectStatus.Unknown));
            card.SetProgress(project.Document, m, GameStateSnapshot.Create(project.Document.GameId, "preview", "Тест", StatisticsAvailability.Ready, "Тест", objects));
            card.Show(window);
        };
        var layout = new DockPanel(); DockPanel.SetDock(state, Dock.Top); layout.Children.Add(state); layout.Children.Add(view);
        window.Content = layout; window.Closed += (_, _) => view.Dispose(); window.Show(this);
    });

    private void ClearThumbnails()
    {
        Screenshots.ItemsSource = null;
        MarkerIconPreview.Source = null;
        foreach (var image in _thumbnails) image.Dispose();
        _thumbnails.Clear();
    }

    private void FillMarkerList()
    {
        if (_filling) return;
        _filling = true;
        string search = MarkerSearch.Text?.Trim() ?? "";
        var project = _session.Project;
        var markers = project?.Document.Markers.Where(m =>
            (search.Length == 0 || (m.Title + " " + m.Id + " " + m.Achievement?.Id + " " + m.Binding?.ObjectId).Contains(search, StringComparison.OrdinalIgnoreCase)) &&
            (MarkerFilter.SelectedIndex switch { 1 => m.Binding is null && m.Achievement is null, 2 => m.Achievement is not null, 3 => m.Icon is null, _ => true }))
            .OrderBy(m => m.CategoryId).ThenBy(m => m.Title).ToArray() ?? [];
        MarkerList.ItemsSource = markers.Select(m => new ListBoxItem { Tag = m.Id,
            Content = new TextBlock { Text = (project!.Document.Categories.FirstOrDefault(c => c.Id == m.CategoryId)?.Title ?? m.CategoryId) + "\n" + m.Title,
                TextWrapping = TextWrapping.Wrap }, IsSelected = m.Id == _selected }).ToArray();
        MarkerList.SelectedItem = MarkerList.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string?)i.Tag == _selected);
        _filling = false;
    }

    private void FillSavedAchievements()
    {
        if (_session.Project is not { } project) return;
        var guides = project.Document.AchievementGuides.Where(g => g.AppId == SteamAppId).ToArray();
        string signature = JsonSerializer.Serialize(guides.Select(g => new { g.Id, g.Title, g.Description, g.Icon }));
        if (_achievementSignature == signature && Equals(_achievementList.Tag, SteamAppId) && _achievementList.ItemsSource is not null) return;
        var previous = _achievementCatalog.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
        _achievementCatalog = guides.Select(g => new SteamAchievement(g.Id, g.Title, g.Description, previous.GetValueOrDefault(g.Id)?.IconUrl ?? "", "", null, null)).ToArray();
        _achievementSignature = signature;
        _achievementList.Tag = SteamAppId;
        FilterAchievements();
    }
    private void FilterAchievements()
    {
        string? selected = (_achievementList.SelectedItem as AchievementOption)?.Value.Id;
        string search = _achievementSearch.Text?.Trim() ?? "";
        _achievementList.ItemsSource = _achievementCatalog.Where(a => (a.Title + " " + a.Id).Contains(search, StringComparison.OrdinalIgnoreCase)).Select(a => new AchievementOption(a)).ToArray();
        _achievementList.SelectedItem = _achievementList.Items.OfType<AchievementOption>().FirstOrDefault(o => o.Value.Id == selected);
    }

    private void UpdateDocumentStatus()
    {
        SaveButton.IsEnabled = ApplyButton.IsEnabled = _session.Project is not null;
        UndoButton.IsEnabled = _session.CanUndo; RedoButton.IsEnabled = _session.CanRedo;
        DocumentStatus.Text = _session.Project is { } p
            ? $"{(_session.IsDirty || _formDirty ? "● Есть изменения" : "Сохранено")} · {p.Document.Markers.Count} маркеров · {_map.Viewport.Zoom * 100:0}%"
            : "Нет открытой карты";
        if (_session.Project is { } project) Title = $"{(_session.IsDirty || _formDirty ? "* " : "")}GST-DevTools — {project.Document.Title}";
    }

    private async void Shortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.S) { e.Handled = true; await RunAsync(() => SaveAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift))); }
        else if (ctrl && e.Key == Key.O) { e.Handled = true; OpenClick(null, new()); }
        else if (ctrl && e.Key == Key.N) { e.Handled = true; NewClick(null, new()); }
        else if (e.Source is TextBox or NumericUpDown) return;
        else if (ctrl && e.Key == Key.Z) { e.Handled = true; UndoClick(null, new()); }
        else if (ctrl && e.Key == Key.Y) { e.Handled = true; RedoClick(null, new()); }
        else if (ctrl && e.Key == Key.D) { e.Handled = true; DuplicateMarkerClick(null, new()); }
        else if (e.Key == Key.Delete) { e.Handled = true; DeleteMarkerClick(null, new()); }
        else if (e.Key == Key.Escape) { SelectTool.IsChecked = true; e.Handled = true; }
    }

    private void SteamCatalogClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        if (_session.Project is null) throw new InvalidOperationException("Сначала создайте или откройте карту.");
        if (_steamDialog is not null) { _steamDialog.Activate(); return; }
        _steamStatus.Text = "Загрузите каталог игры. Иконки и названия будут включены в .gstmap.";
        _steamDialog = new Window { Title = "Данные проекта · Steam", Width = 560, Height = 440,
            Content = new Border { Padding = new Thickness(24), Child = _steamSettings }, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        _steamDialog.Closed += (_, _) => { ((Border)_steamDialog.Content!).Child = null; _steamDialog = null; };
        _ = _steamDialog.ShowDialog(this);
    });
    private void DiagnosticsClick(object? sender, RoutedEventArgs e) => new BioShockDiagnosticsWindow().Show(this);

    private void AchievementGuidesClick(object? sender, RoutedEventArgs e) => Run(() =>
        OpenAchievementGuides());
    public void OpenAchievementGuides()
    {
        CanLeaveForm();
        if (_session.Project is null) throw new InvalidOperationException("Сначала создайте или откройте карту.");
        if (_guideEditor is not null) { _guideEditor.Activate(); return; }
        var missing = _session.Project.Document.Markers.Select(m => m.Achievement).OfType<MapAchievement>()
            .Where(a => !_session.Project.Document.AchievementGuides.Any(g => g.AppId == a.AppId && string.Equals(g.Id, a.Id, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(a => a.AppId + ":" + a.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        if (missing.Length > 0)
        {
            _session.Change(p =>
            {
                foreach (var achievement in missing)
                    p.Document.AchievementGuides.Add(new() { AppId = achievement.AppId, Id = achievement.Id, Title = achievement.Title, Description = achievement.Description,
                        Icon = p.Document.Markers.FirstOrDefault(m => m.Achievement?.AppId == achievement.AppId && string.Equals(m.Achievement.Id, achievement.Id, StringComparison.OrdinalIgnoreCase))?.Icon });
            });
            Refresh();
        }
        _guideEditor = new AchievementEditorWindow(_session, () => { _achievementList.ItemsSource = null; Refresh(); }, SteamAppId,
            _session.Project.Document.Markers.FirstOrDefault(m => m.Id == _selected)?.Achievement?.Id);
        _guideEditor.Closed += (_, _) => _guideEditor = null;
        _ = _guideEditor.ShowDialog(this);
    }

    private async void ImportGuidesClick(object? sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        CanLeaveForm();
        if (_session.Project is null) throw new InvalidOperationException("Сначала откройте карту.");
        string? path = await PickOpen("Старый каталог руководств достижений", catalog: true);
        if (path is null) return;
        _session.Change(p => AchievementGuideStore.ImportInto(p, path));
        _achievementList.ItemsSource = null; Refresh(); SetMessage("Старые руководства и изображения включены в .gstmap. Исходный JSON не изменён.");
    });
}
