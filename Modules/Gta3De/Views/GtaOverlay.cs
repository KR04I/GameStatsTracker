using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

internal sealed class GtaOverlay : IDisposable
{
    private readonly GtaRadar _preview = new();
    private readonly GameOverlay _host;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly string _settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameStatsTracker", "gta3-de-overlay.txt");
    private bool _enabled, _attached;
    private long _lastFrame;
    private int _gamePid;
    private bool _saveFailed;

    public GtaOverlay()
    {
        _host = new(GtaRadar.HudSize, _preview.Draw);
        try
        {
            if (!File.Exists(_settings)) return;
            var data = File.ReadAllLines(_settings);
            if (data.Length >= 3 && Enum.TryParse<OverlayCorner>(data[1], out var corner) && Enum.IsDefined(corner))
            {
                _enabled = data[0] == "on";
                if (data.Length >= 4 && Enum.TryParse<GtaRadarMode>(data[3], out var mode) && Enum.IsDefined(mode))
                    _preview.Mode = mode;
                _host.Corner = corner;
                _preview.ShowCounters = data[2] == "on";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Update(int pid, Gta3DePlayer? player, Gta3DeHiddenPackageSnapshot? packages, MissionSnapshot? missions, long observedAt)
    {
        _lastFrame = observedAt;
        _gamePid = pid;
        if (!_enabled && !_attached) { _preview.Frame = null; return; }
        _preview.Frame = player is { } position && packages is { Success: true } && Environment.TickCount64 - observedAt < 1500
            ? GtaRadarFrame.Create(position, packages, missions, _preview.Mode) : null;
        Refresh();
    }

    private void Refresh()
    {
        if (_attached) _preview.InvalidateVisual();
        if (_enabled && _preview.Frame != null) _host.Update(_gamePid, _lastFrame);
        else _host.Stop();
        _status.Text = _saveFailed ? "Не удалось сохранить настройки оверлея." :
            !OperatingSystem.IsWindows() ? "Оверлей доступен в Windows." :
            !_enabled ? "Оверлей выключен. Доступен предварительный просмотр." :
            _host.Failed ? "Не удалось показать оверлей." :
            _gamePid == 0 ? "Ожидание поддерживаемой версии GTA III DE." :
            _preview.Frame == null ? "Ожидание координат игрока. Загрузите прохождение." :
            "Данные получены. Переключитесь в игру, чтобы увидеть оверлей.";
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
            File.WriteAllLines(_settings, [_enabled ? "on" : "off", _host.Corner.ToString(), _preview.ShowCounters ? "on" : "off", _preview.Mode.ToString()]);
            _saveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _saveFailed = true; }
        Refresh();
    }

    public Control Settings()
    {
        static TextBlock Label(string title) => new() { Text = title, TextWrapping = TextWrapping.Wrap };
        var enabled = new CheckBox { Content = Label("Показывать радар в игре"), IsChecked = _enabled, IsEnabled = OperatingSystem.IsWindows() };
        var counts = new CheckBox { Content = Label("Показывать прогресс прыжков и RC Toyz"), IsChecked = _preview.ShowCounters };
        var mode = new ComboBox { MinWidth = 220, Name = "RadarCategory" };
        foreach (var value in Enum.GetValues<GtaRadarMode>())
            mode.Items.Add(new ComboBoxItem { Content = Label(GtaRadarTargets.Title(value, false)) });
        mode.SelectedIndex = (int)_preview.Mode;
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            _preview.Mode = (GtaRadarMode)mode.SelectedIndex;
            _preview.Frame = null;
            Save();
        };
        var corner = new ComboBox { MinWidth = 190, SelectedIndex = -1 };
        foreach (var title in new[] { "Слева сверху", "Справа сверху", "Слева снизу", "Справа снизу" })
            corner.Items.Add(new ComboBoxItem { Content = Label(title) });
        corner.SelectedIndex = (int)_host.Corner;
        enabled.IsCheckedChanged += (_, _) => { _enabled = enabled.IsChecked == true; Save(); };
        counts.IsCheckedChanged += (_, _) => { _preview.ShowCounters = counts.IsChecked == true; Save(); };
        corner.SelectionChanged += (_, _) => { if (corner.SelectedIndex >= 0) { _host.Corner = (OverlayCorner)corner.SelectedIndex; Save(); } };
        var options = new StackPanel { Spacing = 10, Children =
        {
            new TextBlock { Text = "Игровой радар", FontSize = 22, FontWeight = FontWeight.SemiBold },
            enabled, Label("Категория целей"), mode, counts, Label("Положение на экране"), corner, _status,
            Label("Север сверху. Белая стрелка — ваш персонаж, бирюзовая указывает на ближайшую цель. Точки обозначают другие невыполненные цели в радиусе радара."),
            Label("Расстояние по прямой. Для точек без известной высоты учитывается только расстояние на плоскости."),
            Label("Используйте оконный режим или окно без рамки. Оверлей виден только при активном окне игры.")
        }};
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 28, Margin = new Thickness(22) };
        _preview.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(_preview, 1);
        grid.Children.Add(options); grid.Children.Add(_preview);
        grid.AttachedToVisualTree += (_, _) => { _attached = true; Refresh(); };
        grid.DetachedFromVisualTree += (_, _) => _attached = false;
        return new ScrollViewer { Content = grid };
    }
    public void Dispose() => _host.Dispose();
}
