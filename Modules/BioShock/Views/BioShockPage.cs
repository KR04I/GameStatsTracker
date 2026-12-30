using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Games.BioShock.Runtime;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

/// <summary>Embedded game details; BioShock sources remain separate from GTA progress.</summary>
public sealed class BioShockPage : UserControl, IDisposable
{
    private readonly GameObjectStateStore _states;
    private readonly string? _configuration;
    private readonly string _saveDirectory;
    private readonly SteamViewModel _steam;
    public SteamViewModel Steam => _steam;
    private readonly BioShockRuntimeMonitor _runtime = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly TextBlock _source = Text("Чтение сохранения…");
    private readonly TextBlock _level = Text("—", 26);
    private readonly TextBlock _save = Text("");
    private readonly TextBlock _diarySummary = Text("Аудиодневники: —");
    private string? _readSavePath;
    private DateTime _readSaveTime;
    private long _readSaveLength;
    private InteractiveMapWindow? _map;
    private AchievementsWindow? _achievements;
    private BioShockProgressWindow? _diaries;
    private BioShockProgressWindow? _quests;
    private bool _busy;
    private bool _closed;
    private BioShockLocalization? _localization;
    private readonly TextBlock _languageStatus = Text("");
    private readonly ComboBox _language = new();

    private readonly IReadOnlyDictionary<string,GameObjectDefinition>? _diariesById;
    private IReadOnlyList<BioShockProgressEntry> DiaryEntries => _localization?.Diaries() ??
        BioShockProgressCatalog.Diaries.Select(d =>
        {
            var o = _diariesById?.GetValueOrDefault(d.Id);
            var title = o?.Title ?? d.Title;
            var prefix = d.Location + " — ";
            return d with { Title = title.StartsWith(prefix, StringComparison.Ordinal) ? title[prefix.Length..] : title, Description = o?.Description ?? d.Description };
        }).ToArray();

    private IReadOnlyList<BioShockProgressEntry> QuestEntries()
    {
        string path = _configuration ?? throw new IOException("Не найден ConfigINI.IBF установленной BioShock.");
        var entries = BioShockProgressCatalog.ReadQuests(File.ReadAllText(path));
        return _localization?.Quests(entries) ?? entries;
    }

    private void ReloadLocalization()
    {
        _localization = null;
        try
        {
            string configuration = _configuration ?? throw new IOException("Установка BioShock не найдена.");
            string preferred = GameStatsTracker.Core.TrackerLanguage.Code switch { "en" => "int", "ru" => "rus", _ => "" };
            string code = _language.SelectedIndex > 0 ? (string)_language.SelectedItem! :
                _language.Items.Cast<string>().FirstOrDefault(c => c.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ?? BioShockLocalization.GameLanguage();
            string path = Path.Combine(Path.GetDirectoryName(configuration)!, $"Localized{code}.lbf");
            _localization = BioShockLocalization.Read(File.ReadAllBytes(path));
            _languageStatus.Text = $"Тексты: {Path.GetFileName(path)}. Используется содержимое файла, включая русификатор.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _languageStatus.Text = $"Локализация недоступна: {ex.Message} Используются исходные названия; прогресс не затронут.";
        }
        _diaries?.SetEntries(DiaryEntries);
        if (_quests is not null)
        {
            try { _quests.SetEntries(QuestEntries()); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { _languageStatus.Text = ex.Message; }
        }
    }

    public BioShockPage(GameObjectStateStore states, Action? back = null, string? gameDirectory = null, GameObjectCatalog? catalog = null,
        int appId = BioShockGame.SteamAppId, GameFolders? folders = null)
    {
        _saveDirectory = folders?.Saves ?? BioShockGame.SaveDirectory;
        _configuration = folders is null ? BioShockProgressCatalog.FindConfiguration() :
            folders.Installation is { } root ? Path.Combine(root, BioShockGame.Configuration) : null;
        _diariesById = catalog?.Objects.Where(o => o.Kind == "audio-diary").ToDictionary(o => o.ObjectId);
        _states = states;
        _steam = new(appId: appId, gameDirectory: gameDirectory, gameId: BioShockGame.Id);
        Background = new SolidColorBrush(Color.Parse("#101216"));
        var languages = new List<string> { "Автоматически (язык GST)" };
        if (_configuration is not null)
        {
            try
            {
                languages.AddRange(Directory.GetFiles(Path.GetDirectoryName(_configuration)!, "Localized*.lbf")
                    .Select(Path.GetFileNameWithoutExtension).Select(n => n![9..]).Where(c => c.Length == 3 && c.All(char.IsAsciiLetter)).Order());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _languageStatus.Text = ex.Message; }
        }
        _language.ItemsSource = languages;
        _language.SelectionChanged += (_, _) => ReloadLocalization();
        _language.SelectedIndex = 0;
        string currentLanguage = GameStatsTracker.Core.TrackerLanguage.Code;
        void FollowLanguage()
        {
            if (currentLanguage == GameStatsTracker.Core.TrackerLanguage.Code) return;
            currentLanguage = GameStatsTracker.Core.TrackerLanguage.Code;
            if (_language.SelectedIndex <= 0) ReloadLocalization();
        }
        AttachedToVisualTree += (_, _) => { GameStatsTracker.Core.TrackerLanguage.Changed += FollowLanguage; FollowLanguage(); };
        DetachedFromVisualTree += (_, _) => GameStatsTracker.Core.TrackerLanguage.Changed -= FollowLanguage;
        var refresh = new Button { Content = "Обновить" };
        var diaries = new Button { Content = "Аудиодневники" };
        diaries.Click += (_, _) =>
        {
            if (_diaries is not null) { _diaries.Activate(); return; }
            _diaries = new(_states, DiaryEntries, false);
            _diaries.Closed += (_, _) => _diaries = null; ShowChild(_diaries);
        };
        var quests = new Button { Content = "Задания" };
        quests.Click += (_, _) =>
        {
            if (_quests is not null) { _quests.Activate(); return; }
            try
            {
                _quests = new(_states, QuestEntries(), true, _steam);
                _quests.Closed += (_, _) => _quests = null; ShowChild(_quests);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { _source.Text = ex.Message; }
        };
        refresh.Click += async (_, _) => await RefreshPageAsync();
        var map = new Button { Content = "Открыть интерактивные карты" };
        map.Click += (_, _) =>
        {
            if (_map is not null) { _map.Activate(); return; }
            _map = new(_states, BioShockGame.Id, applicationDirectory: gameDirectory, steam: _steam);
            _map.Closed += (_, _) => _map = null; ShowChild(_map);
        };
        var achievements = new Button { Content = "Достижения Steam" };
        void OpenAchievements()
        {
            if (_achievements is not null) { _achievements.Activate(); return; }
            _achievements = new() { DataContext = _steam };
            _achievements.Closed += (_, _) => _achievements = null; ShowChild(_achievements);
            if (_steam.RefreshCommand.CanExecute(null)) _steam.RefreshCommand.Execute(null);
        }
        ShowAchievements = OpenAchievements;
        achievements.Click += (_, _) => OpenAchievements();
        var signIn = new Button { Content = "Войти через Steam", Command = _steam.SignInCommand };
        var steamStatus = Text("");
        steamStatus.Bind(TextBlock.TextProperty, new Avalonia.Data.Binding(nameof(SteamViewModel.Status)) { Source = _steam });
        var backButton = new Button { Content = "← Назад", Padding = new Thickness(16, 9), Background = Brush("#292E38"), Foreground = Brushes.White };
        backButton.Click += (_, _) => back?.Invoke();
        var header = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 18 };
        header.Children.Add(backButton);
        var heading = new StackPanel { Spacing = 4, Children = { Text("BioShock", 28), Text("Legacy Edition", 15) } };
        Grid.SetColumn(heading, 1); header.Children.Add(heading);
        Grid.SetColumn(refresh, 2); header.Children.Add(refresh);
        var cover = new Image { Width = 200, Height = 280, Stretch = Stretch.UniformToFill };
        if (gameDirectory is not null && File.Exists(Path.Combine(gameDirectory, "cover.jpg")))
        using (var stream = File.OpenRead(Path.Combine(gameDirectory, "cover.jpg")))
            cover.Source = _cover = new Avalonia.Media.Imaging.Bitmap(stream);
        var hero = new Grid { ColumnDefinitions = new("220,*"), ColumnSpacing = 26 };
        hero.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = cover });
        var heroText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 12,
            Children = { Text("BioShock", 30), Text("Legacy Edition", 17), Text("Steam · 409710"), Text("Прогресс текущей игры · дневники · задания") } };
        Grid.SetColumn(heroText, 1); hero.Children.Add(heroText);
        var panel = new StackPanel { Spacing = 28, Children =
        {
            header, Card(hero), Text("Игровая статистика", 21),
            Card(new StackPanel { Spacing = 12, Children = { Text("Текущая локация", 20), _level, _source, _save } }),
            Card(new StackPanel { Spacing = 12, Children = { Text("Аудиодневники", 21), _diarySummary,
                Text("Сбор определяется по журналу текущего игрока. При закрытой игре используется последнее сохранение."), diaries } }),
            Card(new StackPanel { Spacing = 12, Children = { Text("Задания", 21),
                Text("В основном списке — цели, раскрытые игрой. Активные цели жёлтые, выполненные — зелёные."), quests } }),
            Card(new StackPanel { Spacing = 12, Children = { Text("Интерактивная карта", 20),
                Text("Карта Восторга с привязками аудиодневников. Цвета отметок синхронизируются с подтверждённым прогрессом."), map } }),
            Card(new StackPanel { Spacing = 12, Children = { Text("Достижения", 20), Text("Steam · BioShock Remastered"), steamStatus, achievements, signIn } }),
            Card(new StackPanel { Spacing = 12, Children = { Text("Язык названий и описаний", 20), _language, _languageStatus } })
        } };
        Content = panel;
        _timer.Tick += async (_, _) => await RefreshAsync();
        AttachedToVisualTree += async (_, _) =>
        {
            if (_closed) return;
            _timer.Start(); await RefreshAsync();
            if (!_closed && !_steamInitialized) { _steamInitialized = true; await _steam.InitializeAsync(); }
        };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private Avalonia.Media.Imaging.Bitmap? _cover;
    private bool _steamInitialized;
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static Border Card(Control content) => new() { Background = Brush("#1A1E26"), CornerRadius = new CornerRadius(14), Padding = new Thickness(24), Child = content };
    private void ShowChild(Window child)
    {
        if (TopLevel.GetTopLevel(this) is Window owner) child.Show(owner);
        else child.Show();
    }
    public async Task RefreshPageAsync() { ReloadLocalization(); await RefreshAsync(); }
    public Action ShowAchievements { get; }
    public void Dispose()
    {
        if (_closed) return;
        _closed = true; _timer.Stop(); _diaries?.Close(); _quests?.Close(); _map?.Close(); _achievements?.Close(); _steam.Dispose();
        _cover?.Dispose();
    }
    private static TextBlock Text(string value, double size = 14) => new()
    { Text = value, FontSize = size, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };

    private async Task RefreshAsync()
    {
        if (_busy || _closed) return;
        _busy = true;
        try
        {
            var live = await Task.Run(_runtime.Poll);
            if (_closed) return;
            if (live.Running)
            {
                _readSavePath = null;
                _source.Text = live.Message;
                _save.Text = "Live: выбранный по дате файл .bsb не используется.";
                if (live.Progress is { } progress)
                {
                    var catalog = await Task.Run(ReadDiaryCatalog);
                    if (_closed) return;
                    bool absenceVerified = progress.LevelId.Equals("1-Welcome", StringComparison.OrdinalIgnoreCase);
                    _level.Text = BioShockSaveReader.LevelTitle(progress.LevelId);
                    _states.Publish(GameStateSnapshot.Create(BioShockGame.Id, progress.SessionId, "Память текущего игрока · live",
                        StatisticsAvailability.Ready, progress.Quests is null ? "Дневники прочитаны; задания пока не подтверждены."
                            : "Дневники и задания текущего мира. Выполнено — флаг игры, включая сюжетную замену цели.",
                        ProgressObjects(catalog, progress.Diaries, progress.Quests, absenceVerified)));
                    int count = catalog.Values.Count(progress.Diaries.CollectedClasses.Contains);
                    _diarySummary.Text = $"Аудиодневники: {(absenceVerified ? count.ToString() : $"подтверждено {count}")} / {catalog.Count} · live";
                }
                else
                {
                    _level.Text = "—"; _diarySummary.Text = "Аудиодневники: —";
                    _states.Publish(GameStateSnapshot.Create(BioShockGame.Id, "", "Память BioShock · live",
                        live.Availability, live.Message, []));
                }
                return;
            }
            var result = await Task.Run(() => BioShockSaveLocator.ReadLatestSave(_saveDirectory));
            if (_closed) return;
            _level.Text = result?.Metadata.LevelTitle ?? "Сохранения не найдены";
            _save.Text = result is { } save
                ? $"{save.Metadata.Caption}\n{save.Path}\nИзменено: {save.LastWriteTimeUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}"
                : _saveDirectory;
            _source.Text = "Источник: последнее сохранение .bsb · не live. Игра не запущена.";
            if (result is { } current)
            {
                var info = new FileInfo(current.Path);
                if (_readSavePath != current.Path || _readSaveTime != current.LastWriteTimeUtc || _readSaveLength != info.Length)
                {
                    var data = await Task.Run(() =>
                    {
                        var catalog = ReadDiaryCatalog();
                        byte[] saveBytes = BioShockDiaryReader.ReadSaveBytes(current.Path);
                        var progress = BioShockDiaryReader.Read(saveBytes);
                        BioShockQuestProgress? quests = null;
                        try { quests = BioShockDiaryReader.ReadQuests(saveBytes); }
                        catch (InvalidDataException) { /* Keep diary data if quest serialization is unsupported. */ }
                        var after = new FileInfo(current.Path);
                        if (after.LastWriteTimeUtc != current.LastWriteTimeUtc || after.Length != info.Length) throw new IOException("Игра обновляет сохранение. Чтение будет повторено.");
                        return (catalog, progress, quests);
                    });
                    if (_closed) return;
                    // Collection is proven by the journal on every supported package.
                    // Absence is verified only for the initial, non-returnable level.
                    bool absenceVerified = current.Metadata.LevelId.Equals("1-Welcome", StringComparison.OrdinalIgnoreCase);
                    var objects = ProgressObjects(data.catalog, data.progress, data.quests, absenceVerified);
                    _states.Publish(GameStateSnapshot.Create(BioShockGame.Id, current.Path, "Журнал последнего сохранения .bsb · не live",
                        StatisticsAvailability.Ready, data.quests is null ? "Дневники прочитаны. Формат заданий не поддерживается."
                            : "Дневники и задания прочитаны из сохранения. Выполнено — флаг игры, включая сюжетную замену цели.", objects));
                    int count = data.catalog.Values.Count(data.progress.CollectedClasses.Contains);
                    _diarySummary.Text = $"Аудиодневники: {(absenceVerified ? count.ToString() : $"подтверждено {count}")} / {data.catalog.Count} · по сохранению";
                    _readSavePath = current.Path; _readSaveTime = current.LastWriteTimeUtc; _readSaveLength = info.Length;
                }
            }
            else PublishUnavailable();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!_closed) { _level.Text = "—"; _source.Text = ex.Message; _save.Text = ""; PublishUnavailable(); }
        }
        finally { _busy = false; }
    }

    private void PublishUnavailable()
    {
        _readSavePath = null; _diarySummary.Text = "Аудиодневники: —";
        _states.Publish(GameStateSnapshot.Create(BioShockGame.Id, "", "BioShock",
            StatisticsAvailability.Unavailable, "Нет подтверждённых данных сохранения.", []));
    }

    private static IReadOnlyDictionary<string, string> ReadDiaryCatalog()
    {
        // Progress identity must not depend on translated titles or LBF encoding.
        return BioShockProgressCatalog.DiaryClasses;
    }

    internal static IEnumerable<KeyValuePair<GameObjectKey, GameObjectStatus>> ProgressObjects(
        IReadOnlyDictionary<string, string> catalog, BioShockDiaryProgress progress, BioShockQuestProgress? quests, bool absenceVerified)
    {
        foreach (var pair in catalog)
            yield return new(new("audio-diary", pair.Key), progress.CollectedClasses.Contains(pair.Value)
                ? GameObjectStatus.Completed : absenceVerified ? GameObjectStatus.Available : GameObjectStatus.Unknown);
        if (quests is not null)
            foreach (var pair in quests.Quests)
            {
                yield return new(new("quest", pair.Key), pair.Value.Completed ? GameObjectStatus.Completed
                    : pair.Value.Active ? GameObjectStatus.Discovered : GameObjectStatus.Available);
                if (pair.Value.Hidden is bool hidden)
                    yield return new(new("quest-visible", pair.Key), hidden ? GameObjectStatus.Available : GameObjectStatus.Discovered);
            }
    }
}

public sealed class BioShockModule : IGamePage, IGameFolderProvider
{
    public GameFolderProfile FolderProfile { get; } = new(["BioShock Remastered", "BioShock Legacy Edition"],
        "Build/Final/BioshockHD.exe", [BioShockGame.Configuration], BioShockGame.DocumentsSubfolder,
        BioShockGame.SavePattern, ["SaveGames", "BioShock/SaveGames"], path => BioShockSaveReader.ReadFile(path) is not null);

    private BioShockPage _page = null!;
    public string GameId => BioShockGame.Id;
    public Control Page => _page;
    public SteamViewModel Steam => _page.Steam;
    public void Start(GameStatsTracker.SDK.GameContext context) => _page = new(context.States, context.Back, context.GameDirectory,
        context.Project.Catalog, context.Project.SteamAppId ?? throw new InvalidDataException("Не задан Steam App ID."), context.Folders);
    public void ShowAchievements() => _page.ShowAchievements();
    public void Dispose() => _page?.Dispose();
}
