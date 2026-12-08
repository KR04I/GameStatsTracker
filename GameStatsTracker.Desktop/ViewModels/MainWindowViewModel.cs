using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Monitoring;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly SaveFileReader _saveFileReader = new();
    private readonly Gta3DeMoneyService _moneyService;
    private readonly Gta3DeSaveLocator _saveLocator;
    private readonly Gta3DeHiddenPackageService _hiddenPackageService;
    private readonly StableSaveReader _stableReader = new();
    private readonly DispatcherTimer _syncTimer;
    private readonly CancellationTokenSource _stopSource = new();
    private bool _refreshing;
    private bool _disposed;
    private (string Path, long Length, DateTime WriteTime)? _lastFile;
    private Gta3DeHiddenPackageSnapshot? _lastPackages;
    private string? _lastSyncError;
    private HiddenPackagesWindow? _packagesWindow;

    public HiddenPackagesViewModel HiddenPackages { get; } = new();

    [ObservableProperty]
    private bool isGamesPage = true;

    [ObservableProperty]
    private bool isGameDetailsPage;

    [ObservableProperty]
    private bool isLogsPage;

    [ObservableProperty]
    private GameItemViewModel? selectedGame;

    [ObservableProperty]
    private string moneyDisplay = "—";

    [ObservableProperty]
    private string moneySource = "";

    [ObservableProperty]
    private string moneyStatus = "";

    [ObservableProperty]
    private string logsText = "";

    public ObservableCollection<GameItemViewModel> Games { get; }

    public MainWindowViewModel()
    {
        _moneyService = new Gta3DeMoneyService(
            _saveFileReader,
            message => AppendLog(message));

        _saveLocator = new Gta3DeSaveLocator(
            message => AppendLog(message));
        _hiddenPackageService = new Gta3DeHiddenPackageService(_saveFileReader);
        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _syncTimer.Tick += async (_, _) => await RefreshStatisticsAsync(false);

        Games =
        [
            new GameItemViewModel(
                "Grand Theft Auto III",
                "Definitive Edition",
                "Статистика сохранения и Steam-достижения.",
                "avares://GameStatsTracker.Desktop/Assets/gta3de-cover.jpg",
                OpenGame)
        ];
    }

    [RelayCommand]
    private void ShowGames()
    {
        SelectedGame = null;
        IsGameDetailsPage = false;
        IsLogsPage = false;
        IsGamesPage = true;
    }

    [RelayCommand]
    private void ShowLogs()
    {
        IsGamesPage = false;
        IsGameDetailsPage = false;
        IsLogsPage = true;
    }

    [RelayCommand]
    private void OpenGame(GameItemViewModel game)
    {
        SelectedGame = game;
        IsGamesPage = false;
        IsLogsPage = false;
        IsGameDetailsPage = true;

        AppendLog($"Открыта игра: {game.Title} ({game.Edition}).");
        _syncTimer.Start();
        _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await RefreshStatisticsAsync(true);
    }

    private async Task RefreshStatisticsAsync(bool force)
    {
        if (_refreshing || _disposed) return;
        _refreshing = true;

        try
        {
            var paths = _saveLocator.FindAllSavesByNewest();
            if (paths.Count == 0)
                throw new FileNotFoundException("Сохранения GTA III DE не найдены.");
            string savePath = paths[0];
            var info = new FileInfo(savePath);
            var version = (savePath, info.Length, info.LastWriteTimeUtc);
            if (!force && _lastFile == version) return;

            // Wait for a complete write; never parse a half-written save.
            byte[] data = await _stableReader.ReadStableAsync(savePath, _stopSource.Token);
            if (_disposed) return;
            AppendLog($"Синхронизация: {savePath}");

            Gta3DeMoneySnapshot snapshot =
                _moneyService.ReadSnapshot(savePath, data);

            if (snapshot.Success)
            {
                MoneyDisplay = snapshot.Money!.Value.ToString("N0");
                MoneySource = snapshot.Source;
                MoneyStatus = $"Обновлено {DateTime.Now:HH:mm:ss}";
            }
            else
            {
                MoneyDisplay = "—";
                MoneySource = snapshot.Source;
                MoneyStatus = snapshot.Error ?? "Деньги не определены";
            }

            var packages = _hiddenPackageService.Parse(data, savePath, version.LastWriteTimeUtc);
            if (_lastPackages is not null &&
                string.Equals(_lastPackages.FullPath, savePath, StringComparison.OrdinalIgnoreCase))
            {
                var previouslyCollected = _lastPackages.Packages
                    .Where(p => p.IsCollected).Select(p => p.Number).ToHashSet();
                var added = packages.Packages.Where(p => p.IsCollected && !previouslyCollected.Contains(p.Number));
                var removed = packages.Packages.Where(p => !p.IsCollected && previouslyCollected.Contains(p.Number));
                foreach (var p in added) AppendLog($"Собран спрятанный пакет #{p.Number}: X={p.X}, Y={p.Y}, Z={p.Z}");
                foreach (var p in removed) AppendLog($"Пакет #{p.Number} снова не собран (другое состояние сохранения).");
            }
            else
            {
                AppendLog("Загружено состояние пакетов; это не события подбора: " +
                    string.Join(", ", packages.Packages.Where(p => p.IsCollected).Select(p => $"#{p.Number}")));
            }
            HiddenPackages.Apply(packages);
            _lastPackages = packages;
            _lastFile = version;
            _lastSyncError = null;
        }
        catch (OperationCanceledException) when (_stopSource.IsCancellationRequested)
        {
            // Window is closing.
        }
        catch (InvalidDataException ex)
        {
            // Money has its own reader: an unsupported package layout must not
            // erase an otherwise successful money result.
            if (_lastSyncError != ex.Message) AppendLog($"Ошибка пакетов: {ex.Message}");
            _lastSyncError = ex.Message;
            _lastFile = null;
            HiddenPackages.SetError(ex.Message);
        }
        catch (Exception ex)
        {
            if (_lastSyncError != ex.Message) AppendLog($"Ошибка обновления: {ex.Message}");
            _lastSyncError = ex.Message;
            _lastFile = null;
            HiddenPackages.SetError(ex.Message);

            MoneyDisplay = "—";
            MoneySource = "";
            MoneyStatus = ex.Message;
        }
        finally
        {
            _refreshing = false;
            if (_disposed) _stopSource.Dispose();
        }
    }

    [RelayCommand]
    private void ClearLogs()
    {
        LogsText = "";
    }

    [RelayCommand]
    private void ShowInteractiveMap()
    {
        var mapWindow = new InteractiveMapWindow();
        mapWindow.Show();
        AppendLog("Открыта интерактивная карта спрятанных пакетов.");
    }

    [RelayCommand]
    private void ShowHiddenPackages()
    {
        if (_packagesWindow is not null)
        {
            _packagesWindow.Activate();
            return;
        }
        _packagesWindow = new HiddenPackagesWindow { DataContext = HiddenPackages };
        _packagesWindow.Closed += (_, _) => _packagesWindow = null;
        _packagesWindow.Show();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _syncTimer.Stop();
        _stopSource.Cancel();
        if (!_refreshing) _stopSource.Dispose();
        _packagesWindow?.Close();
    }

    private void AppendLog(string message)
    {
        LogsText += $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}";
    }
}

public sealed class GameItemViewModel
{
    private readonly Action<GameItemViewModel> _openAction;

    public GameItemViewModel(
        string title,
        string edition,
        string description,
        string imagePath,
        Action<GameItemViewModel> openAction)
    {
        Title = title;
        Edition = edition;
        Description = description;
        ImagePath = imagePath;
        ImageSource = LoadImage(imagePath);

        _openAction = openAction;
        OpenCommand = new RelayCommand(Open);
    }

    public string Title { get; }
    public string Edition { get; }
    public string Description { get; }
    public string ImagePath { get; }
    public Bitmap ImageSource { get; }
    public ICommand OpenCommand { get; }
    private void Open()
    {
        _openAction(this);
    }

    private static Bitmap LoadImage(string resourcePath)
    {
        Uri resourceUri = new(resourcePath);

        using Stream stream =
            AssetLoader.Open(resourceUri);

        return new Bitmap(stream);
    }
}
