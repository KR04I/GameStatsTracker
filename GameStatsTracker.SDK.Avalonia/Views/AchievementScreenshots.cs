using System;
using System.Collections.Generic;
using System.IO;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

/// <summary>Owns the guide thumbnails displayed in the achievement details window.</summary>
public sealed class AchievementScreenshots : UserControl
{
    private readonly StackPanel _panel = new() { Spacing = 8 };
    private readonly List<Bitmap> _images = [];
    private SteamAchievementViewModel? _row;
    public AchievementScreenshots()
    {
        Content = _panel;
        DataContextChanged += (_, _) => Observe();
        AttachedToVisualTree += (_, _) => Observe();
        DetachedFromVisualTree += (_, _) => { if (_row is not null) _row.PropertyChanged -= Changed; _row = null; Clear(); };
    }
    private void Observe()
    {
        if (_row is not null) _row.PropertyChanged -= Changed;
        _row = DataContext as SteamAchievementViewModel;
        if (_row is not null) _row.PropertyChanged += Changed;
        Reload();
    }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName is nameof(SteamAchievementViewModel.ScreenshotAssets) or nameof(SteamAchievementViewModel.ScreenshotUris)) Reload(); }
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
        var sources = new List<Func<Stream>>();
        foreach (string path in row.ScreenshotUris) sources.Add(() => AssetLoader.Open(new Uri(path)));
        foreach (byte[] data in row.ScreenshotAssets) sources.Add(() => new MemoryStream(data, writable: false));
        foreach (var open in sources)
        {
            try
            {
                using var stream = open();
                var bitmap = Bitmap.DecodeToWidth(stream, 640);
                _images.Add(bitmap);
                var image = new Image { Source = bitmap, MaxHeight = 240, Stretch = Stretch.Uniform };
                image.PointerPressed += (_, _) =>
                {
                    using var fullStream = open();
                    var full = new Bitmap(fullStream);
                    if (GameStatsTracker.Maps.Avalonia.InlineLayer.Photo(image, full)) return;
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
