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
    private IReadOnlyDictionary<(int AppId, string Id), bool?>? _achievements;
    private readonly Dictionary<string, (byte[] Data, Bitmap Image)> _icons = new();
    private MapPreferences _preferences = new();
    private string? _selected;
    private Point _pressed;
    private Point _last;
    private MapMarker? _pressedMarker;
    private bool _dragged;
    private bool _panning;
    private bool _movingMarker;
    private bool _placing;
    private readonly Dictionary<string, (byte[] Data, Bitmap Image)> _layers = new();
    private MapImageLayer? _pressedLayer;
    private string? _selectedLayer;
    private bool _movingLayer;
    public bool ImageEditing { get; set; }
    public bool PlacementEnabled { get; set; } = true;
    public bool PanOnly { get; set; }
    public event Action<string>? ImageSelected;
    public event Action<string, double, double>? ImageMoved;
    public void SelectImage(string? id) { _selectedLayer = id; InvalidateVisual(); }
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
        var icons = project.Document.Markers.Select(m => m.Icon).OfType<string>().ToHashSet();
        foreach (var key in _icons.Keys.Where(k => !icons.Contains(k)).ToArray())
        { _icons[key].Image.Dispose(); _icons.Remove(key); }
        foreach (var key in icons)
        {
            var bytes = project.GetAsset(key);
            if (_icons.TryGetValue(key, out var cached) && ReferenceEquals(bytes, cached.Data)) continue;
            var bitmap = LocalImages.Decode(bytes);
            if (_icons.Remove(key, out cached)) cached.Image.Dispose();
            _icons.Add(key, (bytes, bitmap));
        }
        foreach (var key in _layers.Keys.Where(k => !project.Document.ImageLayers.Any(l => l.Asset == k)).ToArray())
        { _layers[key].Image.Dispose(); _layers.Remove(key); }
        foreach (var layer in project.Document.ImageLayers)
        {
            var bytes = project.GetAsset(layer.Asset);
            if (_layers.TryGetValue(layer.Asset, out var cached) && ReferenceEquals(bytes, cached.Data)) continue;
            var image = LocalImages.Decode(bytes);
            if (_layers.Remove(layer.Asset, out cached)) cached.Image.Dispose();
            _layers.Add(layer.Asset, (bytes, image));
        }
        _preferences = preferences ?? new();
        Viewport.ImageWidth = _image!.PixelSize.Width;
        Viewport.ImageHeight = _image.PixelSize.Height;
        Viewport.Zoom = _preferences.Zoom;
        Viewport.CenterU = _preferences.CenterU;
        Viewport.CenterV = _preferences.CenterV;
        InvalidateVisual();
    }

    public void SetState(GameStateSnapshot? snapshot) { _snapshot = snapshot; InvalidateVisual(); }
    public void SetAchievements(IReadOnlyDictionary<(int AppId, string Id), bool?>? achievements)
    { _achievements = achievements; InvalidateVisual(); }
    public GameObjectStatus Resolve(MapMarker marker) => _project is null ? GameObjectStatus.Unknown :
        MarkerState.Resolve(_project.Document, marker, _snapshot, _achievements);
    public void Select(string? id) { _selected = id; InvalidateVisual(); }
    public void Refresh() => InvalidateVisual();
    public void Fit()
    {
        Viewport.Zoom = 1; Viewport.CenterU = Viewport.CenterV = 0.5;
        if (_project?.Document.ImageLayers is { Count: > 0 } layers)
        {
            double left = layers.Min(l => l.U), top = layers.Min(l => l.V);
            double right = layers.Max(l => l.U + l.Width), bottom = layers.Max(l => l.V + l.Height);
            Viewport.CenterU = (left + right) / 2; Viewport.CenterV = (top + bottom) / 2;
            Viewport.Zoom = 1 / Math.Max(right - left, bottom - top);
        }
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
                Resolve(marker) == GameObjectStatus.Completed);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse("#101820")), new Rect(Bounds.Size));
        if (_image is null || _project is null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        Viewport.Width = Bounds.Width; Viewport.Height = Bounds.Height;
        var origin = Viewport.ToScreen(0, 0);
        if (_project.Document.ImageLayers.Count == 0) context.DrawImage(_image, new Rect(0, 0, _image.PixelSize.Width, _image.PixelSize.Height),
            new Rect(origin.X, origin.Y, Viewport.ImageWidth * Viewport.Scale, Viewport.ImageHeight * Viewport.Scale));
        foreach (var layer in _project.Document.ImageLayers)
        {
            double u = layer.U, v = layer.V;
            if (_movingLayer && _dragged && layer == _pressedLayer)
            { u += (_last.X - _pressed.X) / (Viewport.ImageWidth * Viewport.Scale); v += (_last.Y - _pressed.Y) / (Viewport.ImageHeight * Viewport.Scale); }
            var p = Viewport.ToScreen(u, v);
            var rect = new Rect(p.X, p.Y, layer.Width * Viewport.ImageWidth * Viewport.Scale, layer.Height * Viewport.ImageHeight * Viewport.Scale);
            var bitmap = _layers[layer.Asset].Image;
            context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), rect);
            if (EditorGestures && ImageEditing && layer.Id == _selectedLayer) context.DrawRectangle(null, new Pen(Brushes.Yellow, 2), rect);
        }
        foreach (var marker in _project.Document.Markers.Where(IsMarkerVisible))
        {
            var p = _movingMarker && _dragged && marker == _pressedMarker
                ? (_last.X, _last.Y) : Viewport.ToScreen(marker.U, marker.V);
            if (p.X < -20 || p.Y < -20 || p.X > Bounds.Width + 20 || p.Y > Bounds.Height + 20) continue;
            var category = _project.Document.Categories.FirstOrDefault(c => c.Id == marker.CategoryId);
            var state = Resolve(marker);
            string color = state switch
            {
                GameObjectStatus.Completed => "#45C987",
                GameObjectStatus.Discovered => "#71B5FF",
                GameObjectStatus.Available when marker.Achievement is not null => "#FF647C",
                GameObjectStatus.Unknown when marker.Binding is not null || marker.Achievement is not null => "#8392A6",
                GameObjectStatus.Available when marker.Binding?.Kind is "mission" or "mission-group" => "#FF647C",
                _ => category?.Color ?? "#E6A15C"
            };
            if (marker.Icon is { } icon && _icons.TryGetValue(icon, out var cachedIcon))
            {
                var rect = new Rect(p.X - 16, p.Y - 16, 32, 32);
                context.DrawRectangle(new SolidColorBrush(Color.Parse(color)), null, rect.Inflate(3));
                context.DrawImage(cachedIcon.Image, new Rect(0, 0, cachedIcon.Image.PixelSize.Width, cachedIcon.Image.PixelSize.Height), rect);
                context.DrawRectangle(null, new Pen(marker.Achievement is null && marker.Id == _selected ? Brushes.Yellow : new SolidColorBrush(Color.Parse(color)), 3), rect.Inflate(2));
                if (state == GameObjectStatus.Completed)
                    context.DrawEllipse(new SolidColorBrush(Color.Parse("#45C987")), new Pen(Brushes.White, 1), new Point(p.X + 13, p.Y + 13), 5, 5);
                continue;
            }
            context.DrawEllipse(new SolidColorBrush(Color.Parse(color)),
                new Pen(marker.Achievement is not null ? new SolidColorBrush(Color.Parse(color)) : marker.Id == _selected ? Brushes.Yellow : Brushes.White,
                    marker.Achievement is not null || marker.Id == _selected ? 3 : 1.5), new Point(p.X, p.Y), 11, 11);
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
        _placing = properties.IsLeftButtonPressed;
        _pressedLayer = EditorGestures && ImageEditing && properties.IsLeftButtonPressed ? HitImage(_pressed) : null;
        _movingLayer = _pressedLayer is not null;
        if (_pressedLayer is not null) { _selectedLayer = _pressedLayer.Id; ImageSelected?.Invoke(_pressedLayer.Id); }
        _pressedMarker = (ImageEditing || PanOnly) && EditorGestures || !properties.IsLeftButtonPressed ? null : Hit(_pressed);
        _movingMarker = EditorGestures && properties.IsLeftButtonPressed && _pressedMarker is not null;
        _panning = !_movingMarker && !_movingLayer;
        _dragged = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (!_panning && !_movingMarker && !_movingLayer)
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
        if ((_movingMarker || _movingLayer) && _dragged) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_panning && !_movingMarker && !_movingLayer) return;
        var point = e.GetPosition(this);
        if (_movingLayer && _pressedLayer is not null)
        {
            if (_dragged && Viewport.Scale > 0) ImageMoved?.Invoke(_pressedLayer.Id,
                Math.Clamp(_pressedLayer.U + (point.X - _pressed.X) / (Viewport.ImageWidth * Viewport.Scale), -1000, 1000),
                Math.Clamp(_pressedLayer.V + (point.Y - _pressed.Y) / (Viewport.ImageHeight * Viewport.Scale), -1000, 1000));
        }
        else if (_dragged && _movingMarker && _pressedMarker is not null)
        {
            var uv = Viewport.FromScreen(point.X, point.Y);
            bool layered = _project!.Document.ImageLayers.Count > 0;
            MarkerMoved?.Invoke(_pressedMarker, Math.Clamp(uv.U, layered ? -1000 : 0, layered ? 1000 : 1), Math.Clamp(uv.V, layered ? -1000 : 0, layered ? 1000 : 1));
        }
        else if (!_dragged && _pressedMarker is not null) MarkerClicked?.Invoke(_pressedMarker);
        else if (!_dragged && _placing && EditorGestures && PlacementEnabled && !ImageEditing && !PanOnly)
        {
            var uv = Viewport.FromScreen(point.X, point.Y);
            if (HitImage(point) is not null || (uv.U is >= 0 and <= 1 && uv.V is >= 0 and <= 1)) PlacementRequested?.Invoke(uv.U, uv.V);
        }
        _movingLayer = _movingMarker = _panning = false;
        e.Pointer.Capture(null);
        SaveViewport(); InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _movingLayer = _movingMarker = _panning = false;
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
        return m.Icon is not null ? Math.Abs(p.X - point.X) <= 19 && Math.Abs(p.Y - point.Y) <= 19 :
            Math.Pow(p.X - point.X, 2) + Math.Pow(p.Y - point.Y, 2) <= 16 * 16;
    });

    private MapImageLayer? HitImage(Point point)
    {
        var uv = Viewport.FromScreen(point.X, point.Y);
        return _project?.Document.ImageLayers.LastOrDefault(l => uv.U >= l.U && uv.U <= l.U + l.Width && uv.V >= l.V && uv.V <= l.V + l.Height);
    }

    private void SaveViewport()
    {
        _preferences.Zoom = Viewport.Zoom; _preferences.CenterU = Viewport.CenterU; _preferences.CenterV = Viewport.CenterV;
        ViewportChanged?.Invoke();
    }
    public void Dispose() { _image?.Dispose(); _image = null; _imageData = null; foreach (var layer in _layers.Values) layer.Image.Dispose(); _layers.Clear(); foreach (var icon in _icons.Values) icon.Image.Dispose(); _icons.Clear(); }
}
