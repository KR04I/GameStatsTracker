using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace GameStatsTracker.SDK;

public enum OverlayCorner { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>One passive HUD per game session. Call from the UI thread. The module owns frame data and drawing.</summary>
public sealed class GameOverlay(PixelSize size, Action<DrawingContext> draw) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private nint _window, _dc, _dib, _previous, _bits;
    private RenderTargetBitmap? _bitmap;
    private int _pid;
    private long _expires;
    private bool _dirty, _visible, _disposed;
    private int _x, _y;
    public OverlayCorner Corner { get; set; }
    public bool Failed { get; private set; }
    public void Update(int gamePid, long observedAt)
    {
        if (_disposed || !OperatingSystem.IsWindows()) return;
        _pid = gamePid;
        _expires = observedAt + 1500;
        _dirty = true;
        if (gamePid <= 0) { Stop(); return; }
        if (!_timer.IsEnabled)
        {
            _timer.Tick += Tick;
            _timer.Start();
        }
        Tick(null, EventArgs.Empty);
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (_disposed || _pid <= 0 || Environment.TickCount64 > _expires) { Stop(); return; }
        var origin = new XY(0, 0);
        nint game = GetForegroundWindow();
        GetWindowThreadProcessId(game, out int pid);
        if (pid != _pid || IsIconic(game) || !GetClientRect(game, out var client) ||
            client.Right < size.Width + 32 || client.Bottom < size.Height + 32 || !ClientToScreen(game, ref origin))
        {
            Hide();
            return;
        }
        int x = origin.X + (Corner is OverlayCorner.TopRight or OverlayCorner.BottomRight ? client.Right - size.Width - 16 : 16);
        int y = origin.Y + (Corner is OverlayCorner.BottomLeft or OverlayCorner.BottomRight ? client.Bottom - size.Height - 16 : 16);
        if (_visible && !_dirty && x == _x && y == _y) return;
        if (_window == 0 && !Create()) { Failed = true; Stop(); return; }
        if (_dirty)
        {
            using (var context = _bitmap!.CreateDrawingContext()) draw(context);
            _bitmap.CopyPixels(new PixelRect(size), _bits, size.Width * size.Height * 4, size.Width * 4);
            _dirty = false;
        }
        var destination = new XY(x, y);
        var dimensions = new XY(size.Width, size.Height);
        var source = new XY(0, 0);
        const uint alpha = 0x01FF0000; // AC_SRC_OVER, source alpha 255, AC_SRC_ALPHA
        uint blend = alpha;
        if (!UpdateLayeredWindow(_window, 0, ref destination, ref dimensions, _dc, ref source, 0, ref blend, 2))
        {
            Failed = true; Stop(); return;
        }
        if (!_visible) ShowWindow(_window, 4); // SW_SHOWNOACTIVATE
        _visible = true; Failed = false; _x = x; _y = y;
    }

    private bool Create()
    {
        // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT | TOPMOST. Mouse input passes through to the game.
        _window = CreateWindowExW(0x080800A8, "STATIC", "GameStatsTracker HUD", 0x80000000,
            0, 0, size.Width, size.Height, 0, 0, 0, 0);
        if (_window == 0) return false;
        _dc = CreateCompatibleDC(0);
        if (_dc == 0) return false;
        var info = new BitmapInfo { HeaderSize = 40, Width = size.Width, Height = -size.Height, Planes = 1, Depth = 32 };
        _dib = CreateDIBSection(_dc, ref info, 0, out _bits, 0, 0);
        if (_dib == 0) return false;
        _previous = SelectObject(_dc, _dib);
        if (_previous == 0) return false;
        _bitmap = new RenderTargetBitmap(size);
        return true;
    }

    private void Hide()
    {
        if (_visible) ShowWindow(_window, 0);
        _visible = false;
    }

    public void Stop()
    {
        _timer.Stop(); _timer.Tick -= Tick;
        _pid = 0;
        Hide();
        _bitmap?.Dispose(); _bitmap = null;
        if (_previous != 0) SelectObject(_dc, _previous);
        if (_dib != 0) DeleteObject(_dib);
        if (_dc != 0) DeleteDC(_dc);
        if (_window != 0) DestroyWindow(_window);
        _window = _dc = _dib = _previous = _bits = 0;
    }
    public void Dispose() { _disposed = true; Stop(); }

    [StructLayout(LayoutKind.Sequential)] private struct XY(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    {
        public int HeaderSize, Width, Height;
        public short Planes, Depth;
        public int Compression, ImageSize, Xppm, Yppm, Palette, Important;
    }
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Bounds rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref XY point);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32")] private static extern bool UpdateLayeredWindow(nint hwnd, nint screen, ref XY dest, ref XY size, nint dc, ref XY source, uint key, ref uint blend, uint flags);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
