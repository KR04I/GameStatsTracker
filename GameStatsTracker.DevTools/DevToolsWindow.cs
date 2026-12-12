using Avalonia.Controls;
using Avalonia.Layout;

namespace GameStatsTracker.DevTools;

public sealed class DevToolsWindow : Window
{
    private EditorWindow? _maps;
    private AchievementEditorWindow? _achievements;
    public DevToolsWindow()
    {
        Title = "GameStatsTracker · DevTools"; Width = 620; Height = 360;
        var maps = new Button { Content = "Интерактивная карта", HorizontalAlignment = HorizontalAlignment.Stretch };
        var achievements = new Button { Content = "Достижения", HorizontalAlignment = HorizontalAlignment.Stretch };
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(32), Spacing = 20,
            Children = { new TextBlock { Text = "Инструменты разработчика", FontSize = 26 }, maps, achievements }
        };
        maps.Click += (_, _) =>
        {
            if (_maps is not null) { _maps.Activate(); return; }
            _maps = new EditorWindow(); _maps.Closed += (_, _) => _maps = null; _maps.Show(this);
        };
        achievements.Click += (_, _) =>
        {
            if (_achievements is not null) { _achievements.Activate(); return; }
            _achievements = new AchievementEditorWindow(); _achievements.Closed += (_, _) => _achievements = null; _achievements.Show(this);
        };
    }
}
