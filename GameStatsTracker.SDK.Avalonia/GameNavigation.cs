using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia;

namespace GameStatsTracker.SDK;

/// <summary>Register once on the module's Page. Order is registration order. Views are created lazily per session.</summary>
public sealed class GameNavigation
{
    public sealed record Entry(string Id, string Title, string Icon, Func<Control> Create, Func<bool>? Visible, Func<string>? Counter);
    private static readonly ConditionalWeakTable<Control, GameNavigation> Pages = new();
    public static GameNavigation For(Control page) => Pages.GetValue(page, _ => new());
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    public IEnumerable<Entry> Entries => _entries.Values;
    public event Action<string>? Requested;
    public void Add(string id, string title, string icon, Func<Control> create, Func<bool>? visible = null, Func<string>? counter = null)
    {
        if (string.IsNullOrWhiteSpace(id) || id == "overview") throw new ArgumentException(nameof(id));
        _entries.Add(id, new(id, title, icon, create, visible, counter));
    }
    public void Open(string id) => Requested?.Invoke(id);

    // Compatibility bridge for existing window-backed sections. Never call Show on an embedded window.
    private static readonly ConditionalWeakTable<Window, Control> Embedded = new();
    public static void ShowDetails(Window owner, Window detail)
    {
        if (!Embedded.TryGetValue(owner, out var host)) { _ = detail.ShowDialog(owner); return; }
        var view = Embed(detail);
        if (!GameStatsTracker.Maps.Avalonia.InlineLayer.TryShow(host, view, () => detail.Close())) detail.Close();
    }
    public static Control Embed(Window source)
    {
        var content = (Control)source.Content!;
        var wrapper = new ContentControl {
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        wrapper.Bind(ContentControl.BackgroundProperty, source.GetObservable(Window.BackgroundProperty));
        wrapper.Bind(Control.DataContextProperty, source.GetObservable(Control.DataContextProperty));
        foreach (var template in source.DataTemplates) wrapper.DataTemplates.Add(template);
        source.Content = null;
        wrapper.Content = content;
        Embedded.Add(source, wrapper);
        return wrapper;
    }
}