using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;
using System;
using System.IO;

namespace GameStatsTracker.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime
            is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var agreement = new AgreementState(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker"));
            static MainWindow CreateLibrary() => new() { DataContext = new MainWindowViewModel() };
            // Create the library (and its feed client) only after the welcome window is accepted.
            desktop.MainWindow = agreement.IsAccepted ? CreateLibrary() : new InformationWindow(agreement, () =>
            {
                desktop.MainWindow = CreateLibrary();
                desktop.MainWindow.Show();
            });
        }

        base.OnFrameworkInitializationCompleted();
    }
}
