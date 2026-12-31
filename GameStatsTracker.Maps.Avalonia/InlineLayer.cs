using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace GameStatsTracker.Maps.Avalonia;

public static class InlineLayer
{
    public static bool TryShow(Control origin, Control content, Action dispose, double maxWidth = 800)
    {
        if (TopLevel.GetTopLevel(origin) is not Window { Content: Grid root } owner || root.Name != "Shell") return false;
        var close = new Button { Content = "×", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new Grid { RowDefinitions = new("Auto,*"), MaxWidth = maxWidth, Background = new SolidColorBrush(Color.Parse("#191E26")) };
        body.Children.Add(close);
        Grid.SetRow(content, 1); body.Children.Add(content);
        var layer = new Border { Padding = new Thickness(22), Background = new SolidColorBrush(Color.Parse("#DC090B10")), Child = body };
        var enabled = root.Children.Where(c => c.IsEnabled).ToArray();
        foreach (var child in enabled) child.IsEnabled = false;
        void Dismiss() => root.Children.Remove(layer);
        void KeyPressed(object? sender, KeyEventArgs e)
        {
            if (layer.IsEnabled && e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
        }
        close.Click += (_, _) => Dismiss();
        layer.DetachedFromVisualTree += (_, _) =>
        {
            owner.RemoveHandler(InputElement.KeyDownEvent, KeyPressed);
            foreach (var child in enabled) child.IsEnabled = true;
            dispose();
        };
        Grid.SetColumnSpan(layer, Math.Max(1, root.ColumnDefinitions.Count));
        root.Children.Add(layer);
        owner.AddHandler(InputElement.KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        close.Focus();
        return true;
    }
    public static bool Photo(Control source, Bitmap image) => TryShow(source,
        new Image { Source = image, Stretch = Stretch.Uniform }, image.Dispose, double.PositiveInfinity);
}