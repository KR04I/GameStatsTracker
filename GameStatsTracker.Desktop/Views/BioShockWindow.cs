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

namespace GameStatsTracker.Desktop.Views;

/// <summary>BioShock sources are deliberately separate from GTA progress and Steam achievements.</summary>
public sealed class BioShockWindow : Window
{
    private readonly GameObjectStateStore _states;
    private readonly SteamViewModel _steam = new(appId: BioShockGame.SteamAppId);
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

    public BioShockWindow(GameObjectStateStore states)
    {
        _states = states;
        Title = "BioShock: Legacy Edition · GameStatsTracker";
        Width = 1000; Height = 760; MinWidth = 720; MinHeight = 500;
        Background = new SolidColorBrush(Color.Parse("#101216"));
        var refresh = new Button { Content = "Обновить" };
        var diaries = new Button { Content = "Аудиодневники" };
        diaries.Click += (_, _) =>
        {
            if (_diaries is not null) { _diaries.Activate(); return; }
            _diaries = new(_states, BioShockProgressCatalog.Diaries, false);
            _diaries.Closed += (_, _) => _diaries = null; _diaries.Show(this);
        };
        var quests = new Button { Content = "Задания" };
        quests.Click += (_, _) =>
        {
            if (_quests is not null) { _quests.Activate(); return; }
            try
            {
                string path = BioShockProgressCatalog.FindConfiguration() ?? throw new IOException("Не найден ConfigINI.IBF установленной BioShock. Каталог заданий недоступен.");
                _quests = new(_states, BioShockProgressCatalog.ReadQuests(File.ReadAllText(path)), true);
                _quests.Closed += (_, _) => _quests = null; _quests.Show(this);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _source.Text = ex.Message; }
        };
        refresh.Click += async (_, _) => await RefreshAsync();
        var map = new Button { Content = "Открыть интерактивные карты" };
        map.Click += (_, _) =>
        {
            if (_map is not null) { _map.Activate(); return; }
            _map = new(_states, BioShockGame.Id, steam: _steam);
            _map.Closed += (_, _) => _map = null; _map.Show(this);
        };
        var achievements = new Button { Content = "Достижения Steam" };
        achievements.Click += (_, _) =>
        {
            if (_achievements is not null) { _achievements.Activate(); return; }
            _achievements = new() { DataContext = _steam };
            _achievements.Closed += (_, _) => _achievements = null; _achievements.Show(this);
            if (_steam.RefreshCommand.CanExecute(null)) _steam.RefreshCommand.Execute(null);
        };
        var signIn = new Button { Content = "Войти через Steam", Command = _steam.SignInCommand };
        var steamStatus = Text("");
        steamStatus.Bind(TextBlock.TextProperty, new Avalonia.Data.Binding(nameof(SteamViewModel.Status)) { Source = _steam });
        var panel = new StackPanel
        {
            Margin = new Thickness(32), Spacing = 20,
            Children =
            {
                Text("BioShock: Legacy Edition", 32), Text("Steam · 409710"), refresh,
                Text("Локация последнего сохранения", 20), _level, _source, _save,
                Text("Прогресс прохождения и предметы", 20),
                diaries, quests,
                _diarySummary,
                Text("Улучшения оружия: —     Little Sisters: —\nДеньги: —     ADAM: —"),
                Text("Дневники читаются из журнала последнего сохранения. Остальные значения пока недоступны. Статусы предметов не выводятся из достижений Steam."),
                map, Text("Карты поставляются отдельно для каждой локации. Дневники обновляются после сохранения игры; остальные неподдерживаемые предметы имеют статус «Нет данных»."),
                achievements, signIn, steamStatus
            }
        };
        Content = new ScrollViewer { Content = panel };
        _timer.Tick += async (_, _) => await RefreshAsync();
        Opened += async (_, _) => { _timer.Start(); await RefreshAsync(); if (!_closed) await _steam.InitializeAsync(); };
        Closed += (_, _) => { _closed = true; _timer.Stop(); _diaries?.Close(); _quests?.Close(); _map?.Close(); _achievements?.Close(); _steam.Dispose(); };
    }

    private static TextBlock Text(string value, double size = 14) => new()
    { Text = value, FontSize = size, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };

    private async Task RefreshAsync()
    {
        if (_busy || _closed) return;
        _busy = true;
        try
        {
            var result = await Task.Run(() => (Running: BioShockDiagnostics.IsRunning(), Save: BioShockDiagnostics.ReadLatestSave()));
            if (_closed) return;
            _level.Text = result.Save?.Metadata.LevelTitle ?? "Сохранения не найдены";
            _save.Text = result.Save is { } save
                ? $"{save.Metadata.Caption}\n{save.Path}\nИзменено: {save.LastWriteTimeUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}"
                : BioShockGame.SaveDirectory;
            _source.Text = result.Running
                ? "Игра запущена. Ниже — только последнее сохранение, не live. Профиль памяти этой сборки ещё не подтверждён."
                : "Источник: заголовок .bsb · не live. Игра не запущена.";
            if (result.Save is { } current)
            {
                var info = new FileInfo(current.Path);
                if (_readSavePath != current.Path || _readSaveTime != current.LastWriteTimeUtc || _readSaveLength != info.Length)
                {
                    var data = await Task.Run(() =>
                    {
                        string configuration = BioShockProgressCatalog.FindConfiguration() ?? throw new IOException("Не найдена установка BioShock для сопоставления дневников.");
                        string localization = Path.Combine(Path.GetDirectoryName(configuration)!, "Localizedint.lbf");
                        var catalog = BioShockDiaryReader.ReadCatalogClasses(File.ReadAllText(localization));
                        if (catalog.Count != BioShockProgressCatalog.Diaries.Count) throw new IOException("Не все дневники удалось однозначно сопоставить с установленной игрой.");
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
                    var objects = data.catalog.Select(pair => new KeyValuePair<GameObjectKey, GameObjectStatus>(
                        new("audio-diary", pair.Key), data.progress.CollectedClasses.Contains(pair.Value)
                            ? GameObjectStatus.Completed : absenceVerified ? GameObjectStatus.Available : GameObjectStatus.Unknown)).ToList();
                    if (data.quests is not null)
                        objects.AddRange(data.quests.Quests.Select(pair => new KeyValuePair<GameObjectKey, GameObjectStatus>(
                            new("quest", pair.Key), pair.Value.Completed ? GameObjectStatus.Completed
                                : pair.Value.Active ? GameObjectStatus.Discovered : GameObjectStatus.Available)));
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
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
}
