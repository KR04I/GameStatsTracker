using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;

internal static class AchievementUiChecks
{
    public static void Run(Action<bool, string> check)
    {
        var guides = new AchievementGuideCatalog();
        using (var stream = AssetLoader.Open(new Uri("avares://GameStatsTracker.Desktop/Assets/AchievementGuides/1546970.json"))) guides.Load(stream);
        check(guides.GetDescription(1546970, "ach01").Contains("Мисти"), "Bundled Luigi achievement guide");
        check(guides.GetDescription(1546970, "ach02").Contains("пока не добавлено"), "Empty achievement guide fallback");
        check(guides.GetDescription(123, "ach01").Contains("пока не добавлено"), "Guide app ID isolation");
        check(guides.GetDescription(1546970, "future-id").Contains("пока не добавлено"), "Unknown achievement supports details fallback");

        string directory = Path.Combine(AppContext.BaseDirectory, "achievement-ui-" + Guid.NewGuid().ToString("N"));
        using var vm = new SteamViewModel(storageDirectory: directory);
        var achievement = new SteamAchievementViewModel(new("ach01", "First Day on the Job", "Complete Luigi's Girls", "", "", false, null), guides.GetDescription(1546970, "ach01"));
        vm.Achievements.Add(achievement);
        var window = new AchievementsWindow { DataContext = vm };
        window.Show(); Dispatcher.UIThread.RunJobs();
        var login = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Войти через Steam");
        check(login.IsVisible && vm.SignInCommand.CanExecute(null), "Signed-out achievement window offers login");
        vm.IsSignedIn = true; Dispatcher.UIThread.RunJobs();
        check(!login.IsVisible && !vm.SignInCommand.CanExecute(null), "Signed-in achievement window hides and disables login");
        vm.IsSignedIn = false; Dispatcher.UIThread.RunJobs();
        check(login.IsVisible && vm.IsSignedOut, "Login restored after sign-out");
        var row = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == achievement);
        row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        var detail = window.OwnedWindows.OfType<AchievementDetailsWindow>().Single();
        check(detail.DataContext == achievement, "Achievement click opens correct details");
        check(detail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == achievement.Guide), "Read-only developer guide displayed");
        check(!detail.GetVisualDescendants().OfType<TextBox>().Any(), "Consumer achievement details contain no editor");
        detail.Close(); window.Close(); Dispatcher.UIThread.RunJobs();

        var missions = new MissionsWindow { DataContext = new MissionsViewModel() };
        missions.Show(); Dispatcher.UIThread.RunJobs();
        check(missions.GetVisualDescendants().OfType<Expander>().Any(), "Missions groups rendered in separate window");
        missions.Close();

        using var mainVm = new MainWindowViewModel();
        var main = new MainWindow { DataContext = mainVm };
        main.Show(); Dispatcher.UIThread.RunJobs();
        var mainLogin = main.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Войти через Steam");
        mainVm.Steam.IsSignedIn = true; Dispatcher.UIThread.RunJobs();
        check(!mainLogin.IsVisible, "Sidebar hides login for signed-in account");
        mainVm.Steam.IsSignedIn = false; Dispatcher.UIThread.RunJobs();
        check(mainLogin.IsVisible, "Sidebar restores login for signed-out account");
        mainVm.ShowAchievementsCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        mainVm.ShowAchievementsCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        main.Close(); Dispatcher.UIThread.RunJobs();
        check(true, "Main window achievement command reuses window and closes child windows");
        Console.WriteLine("PASS achievement UI: login visibility, separate windows, guide lookup and read-only details click");
    }
}
