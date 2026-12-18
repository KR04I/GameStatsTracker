using Avalonia.Controls;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.SDK;

public interface IGamePage : IGameModule
{
    Control Page { get; }
    SteamViewModel Steam { get; }
    void ShowAchievements();
}