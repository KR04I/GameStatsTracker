using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly SaveFileReader _saveFileReader = new();
    private readonly Gta3DeMoneyService _moneyService;
    private readonly Gta3DeSaveLocator _saveLocator;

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
        Refresh();
    }

    [RelayCommand]
    private void Refresh()
    {
        AppendLog("=== Обновление статистики ===");

        try
        {
            string savePath = _saveLocator.FindLatestSave();

            Gta3DeMoneySnapshot snapshot =
                _moneyService.ReadSnapshot(savePath);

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
        }
        catch (Exception ex)
        {
            AppendLog($"Ошибка обновления: {ex.Message}");

            MoneyDisplay = "—";
            MoneySource = "";
            MoneyStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void ClearLogs()
    {
        LogsText = "";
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
