using Avalonia.Controls;
using System;

namespace GameStatsTracker.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is GameStatsTracker.Desktop.ViewModels.MainWindowViewModel model)
                await model.Steam.InitializeAsync();
        };
        Closed += (_, _) => (DataContext as IDisposable)?.Dispose();
    }
}
