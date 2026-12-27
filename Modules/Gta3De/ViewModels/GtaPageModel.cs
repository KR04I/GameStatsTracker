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
        _monitor.Start();
        _ = Steam.InitializeAsync();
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
    [RelayCommand]
    private void ShowDetailedStatistics()
    {
        if (_detailedStatisticsWindow is not null) { _detailedStatisticsWindow.Activate(); return; }
        _monitor.Start();
        _detailedStatisticsWindow = new DetailedStatisticsWindow { DataContext = DetailedStatistics };
        _detailedStatisticsWindow.Closed += (_, _) => _detailedStatisticsWindow = null;
        _detailedStatisticsWindow.Show();
    }
    [RelayCommand]
    public void ShowAchievements()
    {
        _monitor.Start();
        if (_achievementsWindow is not null) { _achievementsWindow.Activate(); return; }
        _achievementsWindow = new AchievementsWindow { DataContext = Steam };
        _achievementsWindow.Closed += (_, _) => _achievementsWindow = null;
        _achievementsWindow.Show();
        // Opening the list shortly after loading the game should reuse the fresh Steam response.
        _ = Steam.InitializeAsync();
    }
    [RelayCommand]
    private void ShowMissions()
    {
        if (_missionsWindow is not null) { _missionsWindow.Activate(); return; }
        _monitor.Start();
        _missionsWindow = new MissionsWindow { DataContext = Missions, Steam = Steam };
        _missionsWindow.Closed += (_, _) => _missionsWindow = null;
        _missionsWindow.Show();
    }

    [RelayCommand]
    private void ShowInteractiveMap()
    {
        if (_mapWindow is not null) { _mapWindow.Activate(); return; }
        _monitor.Start();
        _mapWindow = new InteractiveMapWindow(_states, Gta3DeObjectCatalog.GameId, applicationDirectory: _context.GameDirectory, steam: Steam);
        _mapWindow.Closed += (_, _) => _mapWindow = null;
        _mapWindow.Show(); AppendLog("Открыта локальная интерактивная карта.");
    }
    [RelayCommand]
    private void ShowHiddenPackages()
    {
        if (_packagesWindow is not null) { _packagesWindow.Activate(); return; }
        _monitor.Start();
        _packagesWindow = new HiddenPackagesWindow { DataContext = HiddenPackages };
        _packagesWindow.Closed += (_, _) => _packagesWindow = null; _packagesWindow.Show();
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; Steam.AchievementsChanged -= UpdateMissionAchievements; Steam.Dispose(); _monitor.Dispose(); _packagesWindow?.Close(); _mapWindow?.Close();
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
    }
    public void ShowAchievements() => _model.ShowAchievements();
    public void Dispose() => _model?.Dispose();
}
