using Avalonia.Controls;
using Avalonia.Interactivity;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class MissionsWindow : Window
{
    public SteamViewModel? Steam { get; init; }

    public MissionsWindow() => InitializeComponent();

    private void OpenAchievement(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SteamAchievementViewModel achievement }) return;
        var detail = new AchievementDetailsWindow { DataContext = achievement };
        if (Steam is not null) detail.Follow(Steam);
        GameStatsTracker.SDK.GameNavigation.ShowDetails(this, detail);
    }
}
