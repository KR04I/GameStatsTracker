using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.Maps.Avalonia;

/// <summary>One palette for the tracker and editor, keyed by language-independent tag IDs.</summary>
public sealed class AchievementTagBadge : Border
{
    private static readonly ImmutableSolidColorBrush Surface = new(0xFF141920);
    private static readonly Dictionary<string, ImmutableSolidColorBrush> Accents = new(StringComparer.Ordinal)
    {
        ["story"] = new(0xFF70E39A),
        ["missable"] = new(0xFFFFDB4D),
        ["online"] = new(0xFF61B7FF),
        ["coop"] = new(0xFF4EE2BC),
        ["multiplayer"] = new(0xFF93A5FF),
        ["dlc"] = new(0xFFC18BFF),
        ["grind"] = new(0xFFE3A775),
        ["collectible"] = new(0xFF61E4F5),
        ["buggy"] = new(0xFFFF7474),
        ["rng"] = new(0xFFF598E6),
        ["challenge"] = new(0xFFFF8B55),
        ["difficulty"] = new(0xFFFF699D),
        ["multiple_runs"] = new(0xFF9CCFDB),
        ["ng_plus"] = new(0xFFB4EB74),
        ["timed"] = new(0xFFFFB33D),
        ["hidden"] = new(0xFFB8ACD6),
        ["unobtainable"] = new(0xFFA5AFBC),
        ["completion"] = new(0xFFFFE6A2)
    };

    public AchievementTagBadge(string id)
    {
        var accent = Accents.GetValueOrDefault(id);
        Background = Surface;
        BorderBrush = accent ?? Brushes.White;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(7, 2);
        Child = new TextBlock
        {
            Text = AchievementTag.Label(id), Foreground = BorderBrush, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
    }

    // Retain the plain text content for accessibility and the native checkbox interaction.
    public static CheckBox CreateCheckBox(AchievementTag tag) => new()
    {
        Tag = tag, Content = tag.Title, FontSize = 12,
        ContentTemplate = new FuncDataTemplate<string>((_, _) => new AchievementTagBadge(tag.Id))
    };
}

public sealed class AchievementTagBadges : ItemsControl
{
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public AchievementTagBadges()
    {
        FontSize = 12;
        ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = 6, LineSpacing = 4 });
        ItemTemplate = new FuncDataTemplate<string>((id, _) => id is null ? null : new AchievementTagBadge(id));
    }
}
