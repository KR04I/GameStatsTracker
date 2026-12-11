using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.Maps.Avalonia;

public sealed class MarkerDetailsWindow : Window
{
    private readonly List<Bitmap> _images = [];
    private readonly TextBlock _state = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    public void SetState(string text) => _state.Text = text;

    public MarkerDetailsWindow(MapProject project, MapMarker marker, string state, Action? hide = null)
    {
        Title = marker.Title; Width = 480; Height = 580; MinWidth = 340; MinHeight = 260;
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
        content.Children.Add(new TextBlock { Text = marker.Title, FontSize = 23, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = project.Document.Categories.FirstOrDefault(c => c.Id == marker.CategoryId)?.Title });
        SetState(state); content.Children.Add(_state);
        content.Children.Add(new TextBlock { Text = marker.Description, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        foreach (string path in marker.Screenshots)
        {
            var bitmap = LocalImages.Decode(project.GetAsset(path), thumbnailWidth: 640); _images.Add(bitmap);
            var image = new Image { Source = bitmap, MaxHeight = 230, Stretch = global::Avalonia.Media.Stretch.Uniform };
            image.PointerPressed += (_, _) =>
            {
                // Child window owns its bitmap independently of the details window.
                var full = LocalImages.Decode(project.GetAsset(path));
                var window = new Window { Title = marker.Title, Width = 1000, Height = 740,
                    Content = new Image { Source = full, Stretch = global::Avalonia.Media.Stretch.Uniform } };
                window.Closed += (_, _) => full.Dispose(); window.Show(this);
            };
            content.Children.Add(image);
        }
        if (hide is not null)
        {
            var button = new Button { Content = "Скрыть маркер", HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => { hide(); Close(); }; content.Children.Add(button);
        }
        Content = new ScrollViewer { Content = content };
        Closed += (_, _) => { foreach (var bitmap in _images) bitmap.Dispose(); };
    }
}
