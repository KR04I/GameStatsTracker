using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GameStatsTracker.Desktop.ViewModels;
using System;
using System.Linq;

namespace GameStatsTracker.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) => { if (DataContext is MainWindowViewModel vm) await vm.InitializeAsync(); };
        Closed += (_, _) => (DataContext as IDisposable)?.Dispose();
    }
    private async void AboutClick(object? sender, RoutedEventArgs e) => await new InformationWindow().ShowDialog(this);

    private async void RemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameItemViewModel game }) return;
        var dialog = new Window { Title = "Удаление трекера", Width = 430, Height = 210, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var ok = new Button { Content = "Удалить" };
        var cancel = new Button { Content = "Отмена" };
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Spacing = 18, Margin = new Avalonia.Thickness(24), Children =
        {
            new TextBlock { Text = $"Удалить трекер {game.Title}? Настройки и ручные отметки сохранятся.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, ok } }
        } };
        if (await dialog.ShowDialog<bool>(this)) game.RemoveCommand.Execute(null);
    }
    private async void ImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Установить трекер", FileTypeFilter = [new FilePickerFileType("GST") { Patterns = ["*.gstgame"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await vm.ImportAsync(path);
    }
}
