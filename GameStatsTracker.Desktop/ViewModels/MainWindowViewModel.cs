using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty]
    private bool isGamesPage = true;

    [ObservableProperty]
    private bool isGameDetailsPage;

    [ObservableProperty]
    private GameItemViewModel? selectedGame;

    public ObservableCollection<GameItemViewModel> Games { get; }

    public MainWindowViewModel()
    {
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
        IsGamesPage = true;
    }

    [RelayCommand]
    private void OpenGame(GameItemViewModel game)
    {
        SelectedGame = game;
        IsGamesPage = false;
        IsGameDetailsPage = true;
    }

    [RelayCommand]
    private static void Refresh()
    {
        // Будет реализовано позже.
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
