using Avalonia.Controls;

namespace GameStatsTracker.Desktop.Views;

public partial class AchievementDetailsView : UserControl
{
    internal StackPanel Notes => MapDescription;

    public AchievementDetailsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Scroller.Offset = default;
    }
}
