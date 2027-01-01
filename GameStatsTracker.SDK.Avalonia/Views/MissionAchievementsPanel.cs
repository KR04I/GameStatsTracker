using System.Collections.Generic;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public static class MissionAchievementsPanel
{
    public static Control Create(IEnumerable<SteamAchievementViewModel> achievements, Action<SteamAchievementViewModel>? open = null)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var achievement in achievements)
        {
            var image = new Image { Width = 40, Height = 40, DataContext = achievement };
            image.Bind(Image.SourceProperty, new Binding(nameof(SteamAchievementViewModel.Icon)));
            var text = new StackPanel { Spacing = 3 };
            string statusClass = achievement.Definition.IsUnlocked switch { true => "positive", false => "error", _ => "muted" };
            text.Children.Add(new TextBlock { Text = achievement.Definition.Title, Classes = { statusClass }, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = achievement.UnlockStatus, Classes = { statusClass }, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            var row = new Grid { ColumnDefinitions = new("40,*"), ColumnSpacing = 10 };
            row.Children.Add(image); Grid.SetColumn(text, 1); row.Children.Add(text);
            var button = new Button
            {
                Content = row, DataContext = achievement, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10),
                Classes = { "achievementLink" }
            };
            ToolTip.SetTip(button, "Открыть описание достижения");
            button.Click += (_, _) => open?.Invoke(achievement);
            panel.Children.Add(button);
        }
        return panel;
    }
}
