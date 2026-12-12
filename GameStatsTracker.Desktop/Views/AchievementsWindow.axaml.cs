using Avalonia.Controls;
using Avalonia.Interactivity;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class AchievementsWindow : Window
{
    public AchievementsWindow() => InitializeComponent();

    private void OpenAchievement(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SteamAchievementViewModel achievement })
            _ = new AchievementDetailsWindow { DataContext = achievement }.ShowDialog(this);
    }
}
