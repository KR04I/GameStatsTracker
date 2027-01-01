using System;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

public partial class MainWindow
{
    private readonly Dictionary<string, GameNavigation.Entry> _entries = [];
    private readonly Dictionary<string, Control> _views = [];
    private readonly Stack<string> _past = new(), _future = new();
    private string _current = "overview";
    private GameNavigation? _navigation;
    private MainWindowViewModel? _observed;
    private void InitializeNavigation()
    {
        DataContextChanged += (_, _) => Attach(DataContext as MainWindowViewModel);
        Closed += (_, _) => { _panel?.Close(); Attach(null); };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && _panel != null) { _panel.Close(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _past.Count > 0) { BackClick(this, e); e.Handled = true; }
        };
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (_panel != null || !Deck.IsEffectivelyEnabled) return;
            switch (e.GetCurrentPoint(this).Properties.PointerUpdateKind)
            {
                case PointerUpdateKind.XButton1Pressed: BackClick(this, e); e.Handled = true; break;
                case PointerUpdateKind.XButton2Pressed: ForwardClick(this, e); e.Handled = true; break;
            }
        }, RoutingStrategies.Tunnel);
    }
    private void Attach(MainWindowViewModel? vm)
    {
        if (_observed != null) _observed.PropertyChanged -= ChangedPage;
        _observed = vm;
        if (vm != null) vm.PropertyChanged += ChangedPage;
        ResetSections(vm?.GameContent);
    }
    private void ChangedPage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.GameContent)) ResetSections(_observed?.GameContent);
    }
    internal void ResetSections(Control? page)
    {
        if (_navigation != null) _navigation.Requested -= Navigate;
        _navigation = page == null ? null : GameNavigation.For(page);
        foreach (var view in _views.Values.Where(v => v != Overview)) Deck.Children.Remove(view);
        SectionMenu.Children.Clear(); _views.Clear(); _entries.Clear(); _past.Clear(); _future.Clear();
        _views.Add("overview", Overview);
        Overview.IsVisible = true; _current = "overview";
        LegacyAchievements.IsVisible = _observed?.HasSteam == true && _navigation?.Entries.Any() != true;
        Overview.Offset = default;
        Overview.Padding = new Thickness(page is null ? 40 : 24);
        if (_navigation != null)
        {
            _navigation.Requested += Navigate;
            AddSection(new("overview", "Обзор", "▣", () => Overview, null, null));
            foreach (var entry in _navigation.Entries)
                if (entry.Visible?.Invoke() != false) AddSection(entry);
        }
        else if (!SidePanel.IsVisible) ToggleMenu(this, new RoutedEventArgs());
        UpdateHeader();
    }
    private void AddSection(GameNavigation.Entry entry)
    {
        _entries.Add(entry.Id, entry);
        var label = new TextBlock { Text = entry.Title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var row = new Grid { ColumnDefinitions = new("22,*,Auto") };
        row.Children.Add(new TextBlock { Text = entry.Icon, Classes = { "link" } });
        Grid.SetColumn(label, 1); row.Children.Add(label);
        if (entry.Counter is { } read)
        {
            var badge = new TextBlock { FontSize = 11, Classes = { "positive" }, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(badge, 2); row.Children.Add(badge);
            var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => badge.Text = read();
            badge.AttachedToVisualTree += (_, _) => { badge.Text = read(); timer.Start(); };
            badge.DetachedFromVisualTree += (_, _) => timer.Stop();
        }
        var button = new Button { Classes = { "section" }, Tag = entry.Id, Content = row, Padding = new Thickness(10, 9),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => Navigate(entry.Id);
        SectionMenu.Children.Add(button);
    }
    private void Navigate(string id)
    {
        if (id == _current || !_entries.ContainsKey(id)) return;
        _past.Push(_current); _future.Clear(); Display(id);
    }
    private void Display(string id)
    {
        if (!_views.TryGetValue(id, out var view))
        {
            try { view = _entries[id].Create(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                var retry = new Button { Content = "Повторить" };
                var error = new StackPanel { Spacing = 12, Margin = new Thickness(20), Children =
                    { new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap }, retry } };
                retry.Click += (_, _) => { Deck.Children.Remove(error); _views.Remove(id); Display(id); };
                view = error;
            }
            _views.Add(id, view); Deck.Children.Add(view);
        }
        foreach (var pair in _views) pair.Value.IsVisible = pair.Key == id;
        _current = id; UpdateHeader();
    }
    private void UpdateHeader()
    {
        SectionTitle.Text = _entries.GetValueOrDefault(_current)?.Title ?? "";
        GoBack.IsEnabled = _navigation != null; GoForward.IsEnabled = _future.Count > 0;
        foreach (var item in SectionMenu.Children.OfType<Button>())
            item.Classes.Set("currentSection", Equals(item.Tag, _current));
    }
    private void BackClick(object? sender, RoutedEventArgs e)
    {
        if (!_past.TryPop(out var id))
        {
            if (_navigation != null) _observed?.ShowGamesCommand.Execute(null);
            return;
        }
        _future.Push(_current); Display(id);
    }
    private void ForwardClick(object? sender, RoutedEventArgs e)
    {
        if (!_future.TryPop(out var id)) return;
        _past.Push(_current); Display(id);
    }
    private void ToggleMenu(object? sender, RoutedEventArgs e)
    {
        SidePanel.IsVisible = !SidePanel.IsVisible;
        Shell.ColumnDefinitions[0].Width = new GridLength(SidePanel.IsVisible ? 250 : 0);
    }
    private Window? _panel;
    private System.Threading.Tasks.Task<bool> Confirm(Window source, Button ok, Button cancel, Func<bool>? valid = null)
    {
        var result = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        bool accepted = false;
        ok.Click += (_, _) => { if (valid?.Invoke() == false) return; accepted = true; source.Close(); };
        cancel.Click += (_, _) => source.Close();
        source.Closed += (_, _) => result.TrySetResult(accepted);
        ShowPanel(source);
        return result.Task;
    }
    private void ShowPanel(Window source)
    {
        _panel?.Close();
        _panel = source;
        // The panel supplies its own themed surface. Do not cover it with the native
        // background of a Window that was never attached to the main visual tree.
        source.Background = Brushes.Transparent;
        var body = GameNavigation.Embed(source);
        foreach (var child in Shell.Children) child.IsEnabled = false;
        var panel = new Border { Background = new SolidColorBrush(Color.Parse("#CC090B10")), Padding = new Thickness(24),
            Child = new Border { Classes = { "surface" }, CornerRadius = new CornerRadius(12),
                MaxWidth = source.Width, VerticalAlignment = VerticalAlignment.Center, Child = body } };
        Grid.SetColumnSpan(panel, 2); Shell.Children.Add(panel);
        source.Closed += (_, _) =>
        {
            Shell.Children.Remove(panel);
            foreach (var child in Shell.Children) child.IsEnabled = true;
            _panel = null;
        };
    }
}
