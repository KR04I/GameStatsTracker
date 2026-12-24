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
            // Distributed builds wait for acceptance before accessing the catalog.
            desktop.MainWindow = !agreement.ShouldShowWelcome ? CreateLibrary() : new InformationWindow(agreement, () =>
            {
                desktop.MainWindow = CreateLibrary();
                desktop.MainWindow.Show();
            });
        }

        base.OnFrameworkInitializationCompleted();
    }
}
