using System.Linq;
using GameStatsTracker.SDK;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Games.Gta3De.Monitoring;
using GameStatsTracker.Games.Gta3De.Services;
using System;
using System.IO;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class GtaPageModel : ObservableObject, IDisposable
{
    private readonly GameObjectStateStore _states;
    private readonly Gta3DeStatisticsMonitor _monitor;
    private readonly GtaOverlay _overlay = new();
    private HiddenPackagesWindow? _packagesWindow;
    private MissionsWindow? _missionsWindow;
    private DetailedStatisticsWindow? _detailedStatisticsWindow;
    public DetailedStatisticsViewModel DetailedStatistics { get; } = new();
    private AchievementsWindow? _achievementsWindow;
    private InteractiveMapWindow? _mapWindow;
    private readonly GameContext _context;
    public string Title => _context.Project.Title;
    public string Edition => _context.Project.Edition;
    public Bitmap? ImageSource { get; }
    [RelayCommand] private void ShowGames() => _context.Back();
    private void AppendLog(string message) => _context.Log(message);
    private bool _disposed;
    public HiddenPackagesViewModel HiddenPackages { get; } = new();
    public MissionsViewModel Missions { get; }
    public SteamViewModel Steam { get; }

    [ObservableProperty] private string moneyDisplay = "—";
    [ObservableProperty] private string moneySource = "";
    [ObservableProperty] private string moneyStatus = "";
    public GtaPageModel(GameContext context, string? steamStorageDirectory = null)
    {
        _states = context.States;
        _context = context;
        Missions = new(context.Project.Catalog);
        var cover = Path.Combine(context.GameDirectory, "cover.jpg");
        if (File.Exists(cover)) ImageSource = new Bitmap(cover);
        Steam = new(storageDirectory: steamStorageDirectory, appId: context.Project.SteamAppId ?? 0,
            gameDirectory: context.GameDirectory, gameId: context.Project.GameId);
        Steam.SetRouteMissionTitles(Missions.Rows.ToDictionary(row => row.Definition.Id, row => row.Definition.Title));
        Steam.ApplyRouteProgress(GtaIslandProgress.Read(_states.Get(Gta3DeObjectCatalog.GameId)));
        _states.Changed += OnGameState;
        Steam.AchievementsChanged += UpdateMissionAchievements;
        UpdateMissionAchievements();
        _monitor = new(_states, context.Folders.Saves);
        _monitor.DetailedStatisticsChanged += snapshot => OnUi(() => { DetailedStatistics.Apply(snapshot); Steam.ApplyStatistics(snapshot.Source, snapshot.Rows.ToDictionary(r => r.Id, r => r.Value)); });
        _monitor.MissionsChanged += snapshot => OnUi(() => Missions.Apply(snapshot));
        _monitor.MissionsUnavailable += message => OnUi(() => Missions.SetUnavailable(message));
        _monitor.Log += message => OnUi(() => AppendLog(message));
        _monitor.PackagesChanged += (snapshot, live) => OnUi(() => HiddenPackages.Apply(snapshot, live));
        _monitor.PackagesUnavailable += error => OnUi(() => HiddenPackages.SetError(error));
        _monitor.MoneyChanged += snapshot => OnUi(() =>
        {
            MoneyDisplay = snapshot.Success ? snapshot.Money!.Value.ToString("N0") : "—";
            MoneySource = snapshot.Success ? $"По сохранению · {snapshot.Source}" : snapshot.Source;
            MoneyStatus = snapshot.Success ? $"По сохранению · обновлено {DateTime.Now:HH:mm:ss} (не live)" : snapshot.Error ?? "Деньги не определены";
        });
        _monitor.MoneyError += error => OnUi(() => { MoneyDisplay = "—"; MoneySource = ""; MoneyStatus = error; });
        _monitor.LiveFrame += (pid, player, packages, missions) =>
        {
            long observedAt = Environment.TickCount64;
            OnUi(() => _overlay.Update(pid, player, packages, missions, observedAt));
        };
        _monitor.Start();
        _ = Steam.InitializeAsync();
    }
    private void OnGameState(GameStateSnapshot snapshot)
    {
        if (snapshot.GameId == Gta3DeObjectCatalog.GameId)
            OnUi(() => Steam.ApplyRouteProgress(GtaIslandProgress.Read(_states.Get(Gta3DeObjectCatalog.GameId))));
    }
    private void UpdateMissionAchievements()
    {
        foreach (var mission in Missions.Rows)
        {
            mission.Achievements.Clear();
            foreach (var achievement in Steam.GetMissionAchievements(mission.Definition.Id)) mission.Achievements.Add(achievement);
        }
    }

    private void OnUi(Action action) => Dispatcher.UIThread.Post(() => { if (!_disposed) action(); });

    [RelayCommand] private void Refresh() => _monitor.Refresh();
    private GameNavigation _navigation = new();
    internal void Register(Avalonia.Controls.Control page)
    {
        _navigation = GameNavigation.For(page);
        _navigation.Add("statistics", "Статистика", "▥", () => GameNavigation.Embed(
            _detailedStatisticsWindow = new DetailedStatisticsWindow { DataContext = DetailedStatistics }));
        _navigation.Add("missions", "Миссии", "☷", () => GameNavigation.Embed(
            _missionsWindow = new MissionsWindow { DataContext = Missions, Steam = Steam }), counter: () => Missions.CompactProgress);
        _navigation.Add("packages", "Скрытые пакеты", "◇", () => GameNavigation.Embed(
            _packagesWindow = new HiddenPackagesWindow { DataContext = HiddenPackages }), counter: () => HiddenPackages.Progress.Replace(" ", ""));
        _navigation.Add("achievements", "Достижения", "★", () => GameNavigation.Embed(
            _achievementsWindow = new AchievementsWindow { DataContext = Steam }), () => _context.Project.SteamAppId != null);
        _navigation.Add("overlay", "Оверлей", "◎", _overlay.Settings);
        _navigation.Add("map", "Интерактивная карта", "⌖", () => GameNavigation.Embed(
            _mapWindow = new InteractiveMapWindow(_states, Gta3DeObjectCatalog.GameId, applicationDirectory: _context.GameDirectory, steam: Steam)),
            () => Directory.Exists(Path.Combine(_context.GameDirectory, "BundledMaps")));
    }
    [RelayCommand] private void ShowDetailedStatistics() => _navigation.Open("statistics");
    [RelayCommand] public void ShowAchievements() => _navigation.Open("achievements");
    [RelayCommand] private void ShowMissions() => _navigation.Open("missions");
    [RelayCommand] private void ShowInteractiveMap() => _navigation.Open("map");
    [RelayCommand] private void ShowHiddenPackages() => _navigation.Open("packages");
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _overlay.Dispose(); _states.Changed -= OnGameState; Steam.AchievementsChanged -= UpdateMissionAchievements; Steam.Dispose(); _monitor.Dispose(); _packagesWindow?.Close(); _mapWindow?.Close();
        _missionsWindow?.Close(); _achievementsWindow?.Close();
        _detailedStatisticsWindow?.Close();
        ImageSource?.Dispose();
    }
}

public sealed class GtaModule : IGamePage, IGameFolderProvider
{
    public GameFolderProfile FolderProfile { get; } = new(
        ["GTA III - The Definitive Edition", "GTA III Definitive Edition", "Grand Theft Auto III - The Definitive Edition"],
        "Gameface/Binaries/Win64/LibertyCity.exe", ["Gameface/Content/Paks/pakchunk0-WindowsNoEditor.pak"],
        Gta3DeSaveLocator.DocumentsSubfolder, Gta3DeSaveLocator.SavePattern,
        ["Profiles", "Gameface/Saved/SaveGames", "SaveGames"], Gta3DeSaveLocator.IsSupportedSave, HasProfiles: true);

    private GtaPageModel _model = null!;
    public string GameId => Gta3DeObjectCatalog.GameId;
    public SteamViewModel Steam => _model.Steam;
    public Avalonia.Controls.Control Page { get; private set; } = null!;
    public void Start(GameContext context)
    {
        _model = new(context);
        Page = new GtaPage { DataContext = _model };
        _model.Register(Page);
    }
    public void ShowAchievements() => _model.ShowAchievements();
    public void Dispose() => _model?.Dispose();
}
