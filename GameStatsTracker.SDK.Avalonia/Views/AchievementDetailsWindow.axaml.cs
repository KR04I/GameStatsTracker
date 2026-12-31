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
        SetMapDescription(Details, project, marker, _images, this);
    }
    internal static void SetMapDescription(AchievementDetailsView view, MapProject project, MapMarker marker, List<Bitmap> images, Window owner)
    {
        var notes = view.Notes.Children;
        notes.Clear();
        foreach (var image in images) image.Dispose();
        images.Clear();
        if (!string.IsNullOrWhiteSpace(marker.Description))
            notes.Add(new SelectableTextBlock { Text = marker.Description, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        foreach (string path in marker.Screenshots)
        {
            var bitmap = LocalImages.Decode(project.GetAsset(path), thumbnailWidth: 640); images.Add(bitmap);
            var image = new Image { Source = bitmap, MaxHeight = 240, Stretch = Stretch.Uniform };
            image.PointerPressed += (_, _) =>
            {
                var full = LocalImages.Decode(project.GetAsset(path));
                if (GameStatsTracker.Maps.Avalonia.InlineLayer.Photo(image, full)) return;
                var window = new Window { Title = marker.Title, Width = 1000, Height = 740,
                    Content = new Image { Source = full, Stretch = Stretch.Uniform } };
                window.Closed += (_, _) => full.Dispose(); window.Show(owner);
            };
            notes.Add(image);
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
