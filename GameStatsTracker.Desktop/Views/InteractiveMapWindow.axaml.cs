using Avalonia.Controls;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class InteractiveMapWindow : Window
{
    public InteractiveMapWindow()
    {
        InitializeComponent();
        DataContext = new InteractiveMapViewModel();
    }
}
