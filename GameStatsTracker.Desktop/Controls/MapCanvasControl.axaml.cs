using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GameStatsTracker.Desktop.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GameStatsTracker.Desktop.Controls;

public partial class MapCanvasControl : UserControl
{
    private const string TileBaseUrl = "https://tiles.mapgenie.io/games/grand-theft-auto-3/liberty-city/atlas-v2/{z}/{x}/{y}.png";
    private const int TileSize = 256;
    private const int MinZoom = 8;
    private const int MaxZoom = 14;

    // Bounds карты MapGenie в нормализованных координатах: [lngMin, latMin, lngMax, latMax]
    private const double LngMin = -1.4;
    private const double LngMax = 0.0;
    private const double LatMin = 0.0;
    private const double LatMax = 1.4;

    private readonly HttpClient _httpClient;
    private readonly Dictionary<string, Bitmap> _tileCache = new();
    private readonly List<MarkerControl> _markers = new();

    private int _zoom = 10;
    private double _offsetX;
    private double _offsetY;
    private bool _isDragging;
    private Point _lastPointerPos;
    private InteractiveMapViewModel? _viewModel;
    private CancellationTokenSource? _loadCts;

    public MapCanvasControl()
    {
        InitializeComponent();
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        _httpClient.DefaultRequestHeaders.Referrer = new Uri("https://mapgenie.io/grand-theft-auto-3/maps/liberty-city");
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (DataContext is InteractiveMapViewModel vm)
        {
            _viewModel = vm;
            vm.Packages.CollectionChanged += (_, _) => UpdateMarkers();
            foreach (var pkg in vm.Packages)
            {
                pkg.PropertyChanged += (_, ev) =>
                {
                    if (ev.PropertyName == nameof(HiddenPackageItemViewModel.IsCollected))
                    {
                        Dispatcher.UIThread.Post(UpdateMarkers);
                    }
                };
            }
            Dispatcher.UIThread.Post(() =>
            {
                CenterOnMap();
                LoadTiles();
                UpdateMarkers();
            });
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_viewModel != null)
        {
            LoadTiles();
            UpdateMarkers();
        }
    }

    /// <summary>
    /// Мировые пиксели X для долготы MapGenie.
    /// </summary>
    private double WorldX(double lng)
    {
        var worldSize = TileSize * Math.Pow(2, _zoom);
        return (lng - LngMin) / (LngMax - LngMin) * worldSize;
    }

    /// <summary>
    /// Мировые пиксели Y для широты MapGenie.
    /// </summary>
    private double WorldY(double lat)
    {
        var worldSize = TileSize * Math.Pow(2, _zoom);
        return (1.0 - (lat - LatMin) / (LatMax - LatMin)) * worldSize;
    }

    private void CenterOnMap()
    {
        var canvasWidth = Bounds.Width;
        var canvasHeight = Bounds.Height;
        if (canvasWidth <= 0 || canvasHeight <= 0) return;

        var centerX = WorldX(-0.7);
        var centerY = WorldY(0.7);

        _offsetX = canvasWidth / 2 - centerX;
        _offsetY = canvasHeight / 2 - centerY;
    }

    private async void LoadTiles()
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;

        var canvas = MapCanvas;
        canvas.Children.Clear();
        _markers.Clear();

        var canvasWidth = Bounds.Width;
        var canvasHeight = Bounds.Height;
        if (canvasWidth <= 0 || canvasHeight <= 0) return;

        var maxTile = (int)Math.Pow(2, _zoom);

        // Вычисляем видимую область в мировых координатах
        var startWorldX = -_offsetX;
        var startWorldY = -_offsetY;
        var endWorldX = startWorldX + canvasWidth;
        var endWorldY = startWorldY + canvasHeight;

        var startTileX = Math.Max(0, (int)Math.Floor(startWorldX / TileSize));
        var startTileY = Math.Max(0, (int)Math.Floor(startWorldY / TileSize));
        var endTileX = Math.Min(maxTile - 1, (int)Math.Ceiling(endWorldX / TileSize));
        var endTileY = Math.Min(maxTile - 1, (int)Math.Ceiling(endWorldY / TileSize));

        var tasks = new List<Task>();
        for (int tx = startTileX; tx <= endTileX; tx++)
        {
            for (int ty = startTileY; ty <= endTileY; ty++)
            {
                if (token.IsCancellationRequested) break;
                tasks.Add(LoadTileAsync(tx, ty, token));
            }
        }

        await Task.WhenAll(tasks);
        if (!token.IsCancellationRequested)
        {
            UpdateMarkers();
        }
    }

    private async Task LoadTileAsync(int tileX, int tileY, CancellationToken token)
    {
        var key = $"{_zoom}_{tileX}_{tileY}";
        if (_tileCache.TryGetValue(key, out var cachedBitmap))
        {
            await Dispatcher.UIThread.InvokeAsync(() => AddTileToCanvas(tileX, tileY, cachedBitmap));
            if (token.IsCancellationRequested) return;
            return;
        }

        try
        {
            var url = TileBaseUrl.Replace("{z}", _zoom.ToString())
                                 .Replace("{x}", tileX.ToString())
                                 .Replace("{y}", tileY.ToString());

            var response = await _httpClient.GetAsync(url, token);
            response.EnsureSuccessStatusCode();

            using var stream = await response.Content.ReadAsStreamAsync(token);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, token);
            ms.Position = 0;

            var bitmap = new Bitmap(ms);

            _tileCache[key] = bitmap;
            await Dispatcher.UIThread.InvokeAsync(() => AddTileToCanvas(tileX, tileY, bitmap));
        }
        catch (OperationCanceledException)
        {
            // Загрузка отменена — не показываем тайл
        }
        catch (Exception)
        {
            // Игнорируем ошибки загрузки тайлов
        }
    }

    private void AddTileToCanvas(int tileX, int tileY, Bitmap bitmap)
    {
        var canvas = MapCanvas;

        var image = new Image
        {
            Source = bitmap,
            Width = TileSize,
            Height = TileSize
        };

        Canvas.SetLeft(image, tileX * TileSize + _offsetX);
        Canvas.SetTop(image, tileY * TileSize + _offsetY);
        canvas.Children.Add(image);
    }

    private void UpdateMarkers()
    {
        var canvas = MapCanvas;
        // Удаляем старые маркеры
        foreach (var marker in _markers)
        {
            canvas.Children.Remove(marker);
        }
        _markers.Clear();

        if (_viewModel == null) return;

        foreach (var pkg in _viewModel.Packages)
        {
            var marker = new MarkerControl(pkg.IsCollected);
            var x = WorldX(pkg.Longitude) + _offsetX;
            var y = WorldY(pkg.Latitude) + _offsetY;

            Canvas.SetLeft(marker, x - 9);
            Canvas.SetTop(marker, y - 9);
            marker.ZIndex = 100;

            canvas.Children.Add(marker);
            _markers.Add(marker);

            // Tooltip при наведении
            marker.PointerEntered += (_, _) =>
            {
                marker.ShowTooltip($"Пакет #{_viewModel.Packages.IndexOf(pkg) + 1}", pkg.Description);
            };
            marker.PointerExited += (_, _) =>
            {
                marker.HideTooltip();
            };

            // Клик по маркеру — переключить состояние
            marker.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                pkg.IsCollected = !pkg.IsCollected;
                marker.SetCollected(pkg.IsCollected);
            };
        }

        UpdateZoomText();
    }

    private void UpdateZoomText()
    {
        if (ZoomText != null)
        {
            ZoomText.Text = $"Zoom: {_zoom} | Собрано: {_viewModel?.Packages.Count(p => p.IsCollected) ?? 0}/{_viewModel?.Packages.Count ?? 0}";
        }
    }

    private void MapCanvas_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _isDragging = true;
            _lastPointerPos = e.GetPosition(this);
            ((Control)sender!).Cursor = new Cursor(StandardCursorType.Hand);
        }
    }

    private void MapCanvas_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isDragging = false;
        ((Control)sender!).Cursor = new Cursor(StandardCursorType.Arrow);
    }

    private void MapCanvas_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;

        var pos = e.GetPosition(this);
        var delta = pos - _lastPointerPos;
        _offsetX += delta.X;
        _offsetY += delta.Y;
        _lastPointerPos = pos;

        // Мгновенно сдвигаем уже загруженные элементы без перезагрузки тайлов
        ShiftChildren(delta);

        // Отложенная полная перезагрузка тайлов для новых областей
        LoadTilesDeferred();
    }

    private void ShiftChildren(Point delta)
    {
        var canvas = MapCanvas;
        foreach (var child in canvas.Children)
        {
            Canvas.SetLeft(child, Canvas.GetLeft(child) + delta.X);
            Canvas.SetTop(child, Canvas.GetTop(child) + delta.Y);
        }
    }

    private DispatcherTimer? _deferredLoadTimer;

    private void LoadTilesDeferred()
    {
        if (_deferredLoadTimer == null)
        {
            _deferredLoadTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _deferredLoadTimer.Tick += (_, _) =>
            {
                _deferredLoadTimer!.Stop();
                LoadTiles();
            };
        }
        _deferredLoadTimer.Stop();
        _deferredLoadTimer.Start();
    }

    private void MapCanvas_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y;
        var oldZoom = _zoom;
        var newZoom = _zoom + (delta > 0 ? 1 : -1);
        newZoom = Math.Clamp(newZoom, MinZoom, MaxZoom);

        if (newZoom != oldZoom)
        {
            var pos = e.GetPosition(this);

            // Точка под курсором в мировых координатах до зума
            var worldXBefore = (pos.X - _offsetX) / (TileSize * Math.Pow(2, oldZoom));
            var worldYBefore = (pos.Y - _offsetY) / (TileSize * Math.Pow(2, oldZoom));

            _zoom = newZoom;

            // Сохраняем точку под курсором после зума
            _offsetX = pos.X - worldXBefore * TileSize * Math.Pow(2, _zoom);
            _offsetY = pos.Y - worldYBefore * TileSize * Math.Pow(2, _zoom);

            LoadTiles();
        }
    }
}

/// <summary>
/// Контрол маркера на карте.
/// </summary>
public class MarkerControl : Canvas
{
    private readonly Ellipse _circle;
    private readonly Border _tooltip;
    private readonly TextBlock _tooltipTitle;
    private readonly TextBlock _tooltipDesc;

    public MarkerControl(bool isCollected)
    {
        Width = 18;
        Height = 18;

        _circle = new Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = new SolidColorBrush(isCollected ? Color.Parse("#75D99A") : Color.Parse("#FF647C")),
            Stroke = new SolidColorBrush(Color.Parse("#FFFFFF")),
            StrokeThickness = 2
        };

        Children.Add(_circle);

        // Tooltip
        _tooltipTitle = new TextBlock { FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
        _tooltipDesc = new TextBlock { FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#AEB4C0")), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

        _tooltip = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E61A1E26")),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Width = 220,
            IsVisible = false,
            ZIndex = 1000
        };

        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(_tooltipTitle);
        stack.Children.Add(_tooltipDesc);
        _tooltip.Child = stack;

        Children.Add(_tooltip);
        Canvas.SetLeft(_tooltip, 22);
        Canvas.SetTop(_tooltip, -10);
    }

    public void SetCollected(bool collected)
    {
        _circle.Fill = new SolidColorBrush(collected ? Color.Parse("#75D99A") : Color.Parse("#FF647C"));
    }

    public void ShowTooltip(string title, string description)
    {
        _tooltipTitle.Text = title;
        _tooltipDesc.Text = string.IsNullOrEmpty(description) ? "Нет описания" : description;
        _tooltip.IsVisible = true;
    }

    public void HideTooltip()
    {
        _tooltip.IsVisible = false;
    }
}
