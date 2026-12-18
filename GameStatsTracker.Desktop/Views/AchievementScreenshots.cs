using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

/// <summary>Owns its thumbnails; the same guide media appears in achievements, quests and map cards.</summary>
public sealed class AchievementScreenshots : UserControl
{
    private readonly StackPanel _panel = new() { Spacing = 8 };
    private readonly List<Bitmap> _images = [];
    public AchievementScreenshots()
    {
        Content = _panel;
        DataContextChanged += (_, _) => Reload();
        AttachedToVisualTree += (_, _) => Reload();
        DetachedFromVisualTree += (_, _) => Clear();
    }
    private void Clear()
    {
        _panel.Children.Clear();
        foreach (var image in _images) image.Dispose();
        _images.Clear();
    }
    private void Reload()
    {
        Clear();
        if (DataContext is not SteamAchievementViewModel row) return;
        foreach (string path in row.ScreenshotUris)
        {
            try
            {
                var uri = new Uri(path);
                using var stream = AssetLoader.Open(uri);
                var bitmap = Bitmap.DecodeToWidth(stream, 640);
                _images.Add(bitmap);
                var image = new Image { Source = bitmap, MaxHeight = 240, Stretch = Stretch.Uniform };
                image.PointerPressed += (_, _) =>
                {
                    using var fullStream = AssetLoader.Open(uri);
                    var full = new Bitmap(fullStream);
                    var window = new Window { Title = row.Definition.Title, Width = 1000, Height = 740,
                        Content = new Image { Source = full, Stretch = Stretch.Uniform } };
                    window.Closed += (_, _) => full.Dispose();
                    if (TopLevel.GetTopLevel(this) is Window owner) window.Show(owner);
                    else window.Show();
                };
                _panel.Children.Add(image);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
            { _panel.Children.Add(new TextBlock { Text = "Скриншот руководства недоступен.", Foreground = Brushes.Gray }); }
        }
    }
}
