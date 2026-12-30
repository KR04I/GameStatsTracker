using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.Maps.Avalonia;

/// <summary>Shared by the guide editor and the Steam browser. Each selected tag narrows the list.</summary>
public sealed class AchievementTagFilter : UserControl
{
    private readonly Button _button = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _untagged = new() { Content = "Без тегов" };
    private readonly Dictionary<string, CheckBox> _choices = [];
    private string[] _required = [];
    private bool _updating;
    public event Action? Changed;
    public bool IsActive => _untagged.IsChecked == true || _required.Length != 0;

    public AchievementTagFilter()
    {
        var options = new WrapPanel { Width = 355, ItemSpacing = 14, LineSpacing = 2 };
        foreach (var tag in AchievementTag.All)
        {
            var box = AchievementTagBadge.CreateCheckBox(tag);
            _choices.Add(tag.Id, box);
            options.Children.Add(box);
            box.IsCheckedChanged += (_, _) => Update(() => _untagged.IsChecked = false);
        }
        _untagged.IsCheckedChanged += (_, _) => Update(ClearChoices);
        var clear = new Button { Content = "Снять выбор" };
        clear.Click += (_, _) => Reset();
        _button.Flyout = new Flyout
        {
            Content = new StackPanel { Spacing = 8, Children =
            {
                new TextBlock { Text = "Совпадают все выбранные теги", FontWeight = FontWeight.SemiBold },
                new ScrollViewer { MaxHeight = 260, Content = options },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Children = { _untagged, clear } }
            } }
        };
        Content = _button;
        Reset();
    }

    public bool Matches(IReadOnlyList<string> ids) => _untagged.IsChecked == true ? ids.Count == 0 : _required.All(ids.Contains);

    public void Reset() => Update(() => { _untagged.IsChecked = false; ClearChoices(); });

    private void ClearChoices()
    {
        foreach (var box in _choices.Values) box.IsChecked = false;
    }

    private void Update(Action change)
    {
        if (_updating) return;
        _updating = true;
        try { change(); }
        finally { _updating = false; }
        _required = _choices.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray();
        _button.Content = _untagged.IsChecked == true ? "Без тегов ▾" : _required.Length == 0 ? "Все теги ▾" : $"Теги: {_required.Length} ▾";
        ToolTip.SetTip(_button, _required.Length == 0 ? "Фильтр по тегам" : string.Join(", ", _required.Select(AchievementTag.Label)));
        Changed?.Invoke();
    }
}
