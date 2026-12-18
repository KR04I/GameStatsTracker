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
        {
            var detail = new AchievementDetailsWindow { DataContext = achievement };
            if (DataContext is SteamViewModel steam) detail.Follow(steam);
            _ = detail.ShowDialog(this);
        }
    }
}
