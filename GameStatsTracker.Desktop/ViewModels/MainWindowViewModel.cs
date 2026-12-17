using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Games.Gta3De.Monitoring;
using GameStatsTracker.Games.Gta3De.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly GameObjectStateStore _states = new();
    private readonly Gta3DeStatisticsMonitor _monitor;
    private HiddenPackagesWindow? _packagesWindow;
    private MissionsWindow? _missionsWindow;
    private DetailedStatisticsWindow? _detailedStatisticsWindow;
    public DetailedStatisticsViewModel DetailedStatistics { get; } = new();
    private AchievementsWindow? _achievementsWindow;
    private InteractiveMapWindow? _mapWindow;
    [ObservableProperty] private BioShockPage? bioShockContent;
    [ObservableProperty] private bool isBioShockPage;
    private bool _disposed;
    public HiddenPackagesViewModel HiddenPackages { get; } = new();
    public MissionsViewModel Missions { get; } = new();
    public SteamViewModel Steam { get; } = new();

    [ObservableProperty] private bool isGamesPage = true;
    [ObservableProperty] private bool isGameDetailsPage;
    [ObservableProperty] private bool isLogsPage;
    [ObservableProperty] private GameItemViewModel? selectedGame;
    [ObservableProperty] private string moneyDisplay = "—";
    [ObservableProperty] private string moneySource = "";
    [ObservableProperty] private string moneyStatus = "";
    [ObservableProperty] private string logsText = "";
    public ObservableCollection<GameItemViewModel> Games { get; }

    public MainWindowViewModel()
    {
        Steam.AchievementsChanged += UpdateMissionAchievements;
        UpdateMissionAchievements();
        _monitor = new(_states);
        _monitor.DetailedStatisticsChanged += snapshot => OnUi(() => { DetailedStatistics.Apply(snapshot); Steam.ApplyStatistics(snapshot); });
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
        Games = [new GameItemViewModel("Grand Theft Auto III", "Definitive Edition",
            "Статистика игры и локальные интерактивные карты.",
            "avares://GameStatsTracker.Desktop/Assets/gta3de-cover.jpg", OpenGame),
            new GameItemViewModel("BioShock", "Legacy Edition", "Локация сохранения, достижения и карты Восторга.", "avares://GameStatsTracker.Desktop/Assets/Bioshock-le.jpg", OpenGame)];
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

    [RelayCommand]
    private void ShowGames() { IsBioShockPage = false; SelectedGame = null; IsGameDetailsPage = IsLogsPage = false; IsGamesPage = true; }
    [RelayCommand]
    private void ShowLogs() { IsBioShockPage = false; IsGamesPage = IsGameDetailsPage = false; IsLogsPage = true; }
    [RelayCommand]
    private void OpenGame(GameItemViewModel game)
    {
        if (game.Title == "BioShock")
        {
            BioShockContent ??= new BioShockPage(_states, ShowGames);
            SelectedGame = game; IsGamesPage = IsLogsPage = IsGameDetailsPage = false; IsBioShockPage = true;
            return;
        }
        IsBioShockPage = false;
        SelectedGame = game; IsGamesPage = IsLogsPage = false; IsGameDetailsPage = true;
        AppendLog($"Открыта игра: {game.Title} ({game.Edition})."); _monitor.Refresh();
        if (Steam.RefreshCommand.CanExecute(null)) Steam.RefreshCommand.Execute(null);
    }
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
    private void ShowAchievements()
    {
        _monitor.Start();
        if (_achievementsWindow is not null) { _achievementsWindow.Activate(); return; }
        _achievementsWindow = new AchievementsWindow { DataContext = Steam };
        _achievementsWindow.Closed += (_, _) => _achievementsWindow = null;
        _achievementsWindow.Show();
        if (Steam.RefreshCommand.CanExecute(null)) Steam.RefreshCommand.Execute(null);
    }
    [RelayCommand]
    private void ShowMissions()
    {
        if (_missionsWindow is not null) { _missionsWindow.Activate(); return; }
        _monitor.Start();
        _missionsWindow = new MissionsWindow { DataContext = Missions };
        _missionsWindow.Closed += (_, _) => _missionsWindow = null;
        _missionsWindow.Show();
    }
    [RelayCommand] private void ClearLogs() => LogsText = "";
    [RelayCommand]
    private void ShowInteractiveMap()
    {
        if (_mapWindow is not null) { _mapWindow.Activate(); return; }
        _monitor.Start();
        _mapWindow = new InteractiveMapWindow(_states, Gta3DeObjectCatalog.GameId, steam: Steam);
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
        BioShockContent?.Dispose();
        foreach (var game in Games) game.ImageSource?.Dispose();
    }
    private void AppendLog(string message) => LogsText += $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}";
}

public sealed class GameItemViewModel
{
    private readonly Action<GameItemViewModel> _openAction;
    public GameItemViewModel(string title, string edition, string description, string? imagePath, Action<GameItemViewModel> openAction)
    {
        Title = title; Edition = edition; Description = description; ImagePath = imagePath;
        if (imagePath is not null)
        {
            using Stream stream = AssetLoader.Open(new Uri(imagePath));
            ImageSource = new Bitmap(stream);
        }
        _openAction = openAction; OpenCommand = new RelayCommand(Open);
    }
    public string Title { get; }
    public string Edition { get; }
    public string Description { get; }
    public string? ImagePath { get; }
    public Bitmap? ImageSource { get; }
    public ICommand OpenCommand { get; }
    private void Open() => _openAction(this);
}
