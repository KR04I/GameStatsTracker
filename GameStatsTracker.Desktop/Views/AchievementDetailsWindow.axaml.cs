using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Maps.Avalonia;
using System.Collections.Generic;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class AchievementDetailsWindow : Window
{
    private readonly List<Bitmap> _images = [];
    public AchievementDetailsWindow()
    {
        InitializeComponent();
        Closed += (_, _) => { foreach (var image in _images) image.Dispose(); };
    }
    public void SetMapDescription(MapProject project, MapMarker marker)
    {
        MapDescription.Children.Clear();
        if (!string.IsNullOrWhiteSpace(marker.Description))
            MapDescription.Children.Add(new SelectableTextBlock { Text = marker.Description, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        foreach (string path in marker.Screenshots)
        {
            var bitmap = LocalImages.Decode(project.GetAsset(path), thumbnailWidth: 640); _images.Add(bitmap);
            MapDescription.Children.Add(new Image { Source = bitmap, MaxHeight = 240, Stretch = Stretch.Uniform });
        }
    }
    public void Follow(SteamViewModel steam)
    {
        if (DataContext is not SteamAchievementViewModel initial) return;
        void Update() => DataContext = steam.GetAchievement(initial.Definition.Id, initial.Definition.Title, initial.Definition.Description);
        steam.AchievementsChanged += Update;
        Closed += (_, _) => steam.AchievementsChanged -= Update;
    }
}
