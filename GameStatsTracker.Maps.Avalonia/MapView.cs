using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.Maps.Avalonia;

/// <summary>Local raster + marker renderer. No network, game-specific types or editing commands.</summary>
public sealed class MapView : Control, IDisposable
{
    private Bitmap? _image;
    private byte[]? _imageData;
    private MapProject? _project;
    private GameStateSnapshot? _snapshot;
    private MapPreferences _preferences = new();
    private string? _selected;
    private Point _pressed;
    private Point _last;
    private MapMarker? _pressedMarker;
    private bool _dragged;
    private bool _panning;
    private bool _movingMarker;
    public MapViewport Viewport { get; } = new();
    // Editor owns the actions; the user application never enables these gestures.
    public bool EditorGestures { get; set; }
    public event Action<MapMarker>? MarkerClicked;
    public event Action<double, double>? PlacementRequested;
    public event Action<MapMarker, double, double>? MarkerMoved;
    public event Action? ViewportChanged;

    public MapView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public void SetProject(MapProject project, MapPreferences? preferences = null)
    {
        byte[] data = project.GetAsset(project.Document.BaseImage);
        if (!ReferenceEquals(data, _imageData))
        {
            var bitmap = LocalImages.Decode(data);
            _image?.Dispose(); _image = bitmap; _imageData = data;
        }
        _project = project;
        _preferences = preferences ?? new();
        Viewport.ImageWidth = _image!.PixelSize.Width;
        Viewport.ImageHeight = _image.PixelSize.Height;
        Viewport.Zoom = _preferences.Zoom;
        Viewport.CenterU = _preferences.CenterU;
        Viewport.CenterV = _preferences.CenterV;
        InvalidateVisual();
    }

    public void SetState(GameStateSnapshot? snapshot) { _snapshot = snapshot; InvalidateVisual(); }
    public void Select(string? id) { _selected = id; InvalidateVisual(); }
    public void Refresh() => InvalidateVisual();
    public void Fit()
    {
        Viewport.Zoom = 1; Viewport.CenterU = Viewport.CenterV = 0.5;
        SaveViewport(); InvalidateVisual();
    }
    public void FocusMarker(MapMarker marker)
    {
        Viewport.CenterU = marker.U; Viewport.CenterV = marker.V;
        _selected = marker.Id; SaveViewport(); InvalidateVisual();
    }

    public bool IsMarkerVisible(MapMarker marker)
    {
        if (EditorGestures) return true;
        return !_preferences.HiddenMarkers.Contains(marker.Id) && !_preferences.HiddenCategories.Contains(marker.CategoryId) &&
            !(_preferences.HideCompleted && _project is not null &&
                MarkerState.Resolve(_project.Document, marker, _snapshot) == GameObjectStatus.Completed);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse("#101820")), new Rect(Bounds.Size));
        if (_image is null || _project is null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        Viewport.Width = Bounds.Width; Viewport.Height = Bounds.Height;
        var origin = Viewport.ToScreen(0, 0);
        context.DrawImage(_image, new Rect(0, 0, _image.PixelSize.Width, _image.PixelSize.Height),
            new Rect(origin.X, origin.Y, Viewport.ImageWidth * Viewport.Scale, Viewport.ImageHeight * Viewport.Scale));
        foreach (var marker in _project.Document.Markers.Where(IsMarkerVisible))
        {
            var p = _movingMarker && _dragged && marker == _pressedMarker
                ? (_last.X, _last.Y) : Viewport.ToScreen(marker.U, marker.V);
            if (p.X < -20 || p.Y < -20 || p.X > Bounds.Width + 20 || p.Y > Bounds.Height + 20) continue;
            var category = _project.Document.Categories.FirstOrDefault(c => c.Id == marker.CategoryId);
            var state = MarkerState.Resolve(_project.Document, marker, _snapshot);
            string color = state switch
            {
                GameObjectStatus.Completed => "#45C987",
                GameObjectStatus.Discovered => "#71B5FF",
                GameObjectStatus.Unknown when marker.Binding is not null => "#8392A6",
                GameObjectStatus.Available when marker.Binding?.Kind is "mission" or "mission-group" => "#FF647C",
                _ => category?.Color ?? "#E6A15C"
            };
            context.DrawEllipse(new SolidColorBrush(Color.Parse(color)),
                new Pen(marker.Id == _selected ? Brushes.Yellow : Brushes.White, marker.Id == _selected ? 3 : 1.5), new Point(p.X, p.Y), 11, 11);
            var text = new FormattedText(state == GameObjectStatus.Completed ? "✓" : category?.Symbol ?? "●",
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, 12, Brushes.Black);
            context.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_project is null || _image is null) return;
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed && !properties.IsMiddleButtonPressed) return;
        Viewport.Width = Bounds.Width; Viewport.Height = Bounds.Height;
        _pressed = _last = e.GetPosition(this);
        _pressedMarker = Hit(_pressed);
        _movingMarker = EditorGestures && properties.IsLeftButtonPressed && _pressedMarker is not null;
        _panning = !_movingMarker;
        _dragged = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (!_panning && !_movingMarker)
        {
            var hit = Hit(point);
            ToolTip.SetTip(this, hit?.Title);
            return;
        }
        if (Math.Pow(point.X - _pressed.X, 2) + Math.Pow(point.Y - _pressed.Y, 2) > 16) _dragged = true;
        if (_panning && _dragged && Viewport.Scale > 0)
        {
            Viewport.CenterU -= (point.X - _last.X) / (Viewport.ImageWidth * Viewport.Scale);
            Viewport.CenterV -= (point.Y - _last.Y) / (Viewport.ImageHeight * Viewport.Scale);
            InvalidateVisual();
        }
        _last = point;
        if (_movingMarker && _dragged) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_panning && !_movingMarker) return;
        var point = e.GetPosition(this);
        if (_dragged && _movingMarker && _pressedMarker is not null)
        {
            var uv = Viewport.FromScreen(point.X, point.Y);
            MarkerMoved?.Invoke(_pressedMarker, Math.Clamp(uv.U, 0, 1), Math.Clamp(uv.V, 0, 1));
        }
        else if (!_dragged && _pressedMarker is not null) MarkerClicked?.Invoke(_pressedMarker);
        else if (!_dragged && EditorGestures)
        {
            var uv = Viewport.FromScreen(point.X, point.Y);
            if (uv.U is >= 0 and <= 1 && uv.V is >= 0 and <= 1) PlacementRequested?.Invoke(uv.U, uv.V);
        }
        _movingMarker = _panning = false;
        e.Pointer.Capture(null);
        SaveViewport(); InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _movingMarker = _panning = false;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var point = e.GetPosition(this);
        Viewport.Width = Bounds.Width; Viewport.Height = Bounds.Height;
        Viewport.ZoomAt(point.X, point.Y, e.Delta.Y > 0 ? 1.2 : 1 / 1.2);
        SaveViewport(); InvalidateVisual(); e.Handled = true;
    }

    private MapMarker? Hit(Point point) => _project?.Document.Markers.Where(IsMarkerVisible).Reverse().FirstOrDefault(m =>
    {
        var p = Viewport.ToScreen(m.U, m.V);
        return Math.Pow(p.X - point.X, 2) + Math.Pow(p.Y - point.Y, 2) <= 16 * 16;
    });

    private void SaveViewport()
    {
        _preferences.Zoom = Viewport.Zoom; _preferences.CenterU = Viewport.CenterU; _preferences.CenterV = Viewport.CenterV;
        ViewportChanged?.Invoke();
    }
    public void Dispose() { _image?.Dispose(); _image = null; _imageData = null; }
}
