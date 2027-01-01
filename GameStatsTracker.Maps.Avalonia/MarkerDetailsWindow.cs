using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Core.Statistics;
using Avalonia.Media;

namespace GameStatsTracker.Maps.Avalonia;

public sealed class MarkerDetailsWindow : Window
{
    private readonly MarkerDetailsView _view;
    public Func<string, Control?>? MissionContent { get => _view.MissionContent; set => _view.MissionContent = value; }
    public void SetProgress(MapDocument map, MapMarker marker, GameStateSnapshot? snapshot) => _view.SetProgress(map, marker, snapshot);
    public void SetState(string text) => _view.SetState(text);
    public MarkerDetailsWindow(MapProject project, MapMarker marker, string state, Action? hide = null)
    {
        Title = marker.Title; Width = 480; Height = 580; MinWidth = 340; MinHeight = 260;
        Content = _view = new MarkerDetailsView(project, marker, state, hide is null ? null : () => { hide(); Close(); });
        Closed += (_, _) => _view.Dispose();
    }
}

public sealed class MarkerDetailsView : UserControl, IDisposable
{
    private readonly List<Bitmap> _images = [];
    private readonly TextBlock _state = new() { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private readonly StackPanel _progress = new() { Spacing = 6 };
    // Supplied by the desktop application; the map control does not depend on Steam/UI models.
    public Func<string, Control?>? MissionContent { get; set; }
    public void SetProgress(MapDocument map, MapMarker marker, GameStateSnapshot? snapshot)
    {
        _progress.Children.Clear();
        foreach (var (item, status) in MarkerState.Details(map, marker, snapshot))
        {
            bool mission = item.Kind is "mission" or "quest";
            string text = status switch
            {
                GameObjectStatus.Completed => mission ? "✓ Пройдено" : "✓ Собран / выполнен",
                GameObjectStatus.Available => mission ? "✗ Не пройдено" : "✗ Не собран / не выполнен",
                _ => "— Нет данных"
            };
            var color = new SolidColorBrush(Color.Parse(status switch
            { GameObjectStatus.Completed => "#75D99A", GameObjectStatus.Available => "#FF647C", _ => "#8F96A3" }));
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock { Text = item.Title + "\n" + text, Classes = { status switch { GameObjectStatus.Completed => "positive", GameObjectStatus.Available => "error", _ => "muted" } }, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
            if (mission && MissionContent?.Invoke(item.ObjectId) is { } achievements)
                content.Children.Add(achievements);
            _progress.Children.Add(new Border
            {
                BorderBrush = color, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10),
                Classes = { "surface" },
                Child = content
            });
        }
    }
    public void SetState(string text) => _state.Text = text;

    public MarkerDetailsView(MapProject project, MapMarker marker, string state, Action? hide = null)
    {

        var content = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
        content.Children.Add(new TextBlock { Text = marker.Title, FontSize = 23, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = project.Document.Categories.FirstOrDefault(c => c.Id == marker.CategoryId)?.Title });
        SetState(state); content.Children.Add(_state);
        content.Children.Add(_progress);
        content.Children.Add(new TextBlock { Text = marker.Description, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        foreach (string path in marker.Screenshots)
        {
            var bitmap = LocalImages.Decode(project.GetAsset(path), thumbnailWidth: 640); _images.Add(bitmap);
            var image = new Image { Source = bitmap, MaxHeight = 230, Stretch = global::Avalonia.Media.Stretch.Uniform };
            image.PointerPressed += (_, _) =>
            {
                // Child window owns its bitmap independently of the details window.
                var full = LocalImages.Decode(project.GetAsset(path));
                if (GameStatsTracker.Maps.Avalonia.InlineLayer.Photo(image, full)) return;
                var window = new Window { Title = marker.Title, Width = 1000, Height = 740,
                    Content = new Image { Source = full, Stretch = global::Avalonia.Media.Stretch.Uniform } };
                window.Closed += (_, _) => full.Dispose(); if (TopLevel.GetTopLevel(this) is Window owner) window.Show(owner); else full.Dispose();
            };
            content.Children.Add(image);
        }
        if (hide is not null)
        {
            var button = new Button { Content = "Скрыть маркер", HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => hide(); content.Children.Add(button);
        }
        Content = new ScrollViewer { Content = content };
    }
    public void Dispose()
    {
        foreach (var bitmap in _images) bitmap.Dispose();
        _images.Clear();
    }
}
