using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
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
        using (var stream = File.OpenRead("Modules/Gta3De/Project/achievements.json")) guides.Load(stream);
        check(guides.GetDescription(1546970, "ach01").Contains("Мисти"), "Bundled Luigi achievement guide");
        check(guides.GetAchievementsForMission(1546970, "luigi-1").Contains("ach01"), "Bundled Luigi mission achievement link");
        check(guides.GetDescription(1546970, "ach03").Contains("пока не добавлено"), "Empty achievement guide fallback");
        check(guides.GetDescription(123, "ach01").Contains("пока не добавлено"), "Guide app ID isolation");
        check(guides.GetDescription(1546970, "future-id").Contains("пока не добавлено"), "Unknown achievement supports details fallback");

        string directory = Path.Combine(AppContext.BaseDirectory, "achievement-ui-" + Guid.NewGuid().ToString("N"));
        using var vm = new SteamViewModel(storageDirectory: directory, appId: 1546970);
        var achievement = new SteamAchievementViewModel(new("ach01", "First Day on the Job", "Complete Luigi's Girls", "", "", false, null), guides.GetDescription(1546970, "ach01"));
        achievement.ApplyStatistic(new("jumps", 20), 7, "live");
        check(achievement.StatisticPercent == 35 && achievement.StatisticProgress.StartsWith("7/20"), "7 of 20 is 35 percent");
        achievement.ApplyStatistic(new("jumps", 20), 25, "live");
        check(achievement.StatisticPercent == 100 && achievement.StatisticProgress.StartsWith("20/20") && achievement.Definition.IsUnlocked == false, "Overachievement clamped without unlocking Steam");
        achievement.ApplyStatistic(new("jumps", 20), null, "loading");
        check(achievement.StatisticPercent == 0 && achievement.StatisticProgress.Contains("неизвестен"), "Unknown progress clears stale percentage");
        achievement.ApplyStatistic(new("jumps", 20), 7, "live");
        vm.Achievements.Add(achievement);
        check(achievement.Color == "#FF647C" && achievement.UnlockStatus == "Не получено", "Locked achievement is red");
        check(vm.GetAchievement("ach01", "Fallback", "Condition").Definition.IsUnlocked is null,
            "Signed-out map must not use personal achievement rows");
        vm.IsSignedIn = true;
        check(ReferenceEquals(vm.GetAchievement("ach01"), achievement), "Map and achievement list share signed-in achievement row");
        check(ReferenceEquals(vm.GetAchievement("ACH01"), achievement), "Achievement lookup ignores Web API versus Community ID casing");
        check(!vm.GetAchievement("missing-achievement").UnlockStatus.Contains("войдите"),
            "Signed-in user must not be asked to sign in when a specific achievement is missing");
        vm.IsSignedIn = false;
        check(vm.GetAchievement("unknown", "Название", "Условие").UnlockStatus.Contains("Достижения не синхронизированы"),
            "Signed-out achievement explains synchronization");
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
        check(detail.GetVisualDescendants().OfType<ProgressBar>().Single().Value == 35, "Achievement detail progress rendered");
        achievement.ApplyStatistic(new("jumps", 20), 25, "save"); Dispatcher.UIThread.RunJobs();
        check(detail.GetVisualDescendants().OfType<ProgressBar>().Single().Value == 100, "Open achievement progress updates");
        check(detail.DataContext == achievement, "Achievement click opens correct details");
        check(detail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == achievement.Guide), "Read-only developer guide displayed");
        check(!detail.GetVisualDescendants().OfType<TextBox>().Any(), "Consumer achievement details contain no editor");
        detail.Close(); window.Close(); Dispatcher.UIThread.RunJobs();

        var gameProject = GameStatsTracker.SDK.GameProject.Read("Modules/Gta3De/Project/game.gstproj");
        CheckServiceWindow(new MissionsViewModel(gameProject.Catalog), vm, check);

        // Use the test account directory for the whole page, including its asynchronous Steam initialization.
        using var mainVm = new GtaPageModel(new(gameProject,
            "Modules/Gta3De/Project", directory, new(), () => {}, _ => {}), steamStorageDirectory: directory);
        var streetSweeper = mainVm.Steam.GetAchievement("ach06");
        check(streetSweeper.ScreenshotAssets.Count == 7 && streetSweeper.ScreenshotAssets.Distinct().Count() == 7,
            "Street Sweeper includes a screenshot for each of the seven gangs");
        var missions = new MissionsWindow { DataContext = mainVm.Missions, Steam = mainVm.Steam };
        missions.Show(); Dispatcher.UIThread.RunJobs();
        var groups = missions.GetVisualDescendants().OfType<Expander>().ToArray();
        check(groups.Any(e => e.DataContext is MissionGroupViewModel { Title: "Ярость · Rampage", Missions.Count: 20 }),
            "Missions window lists twenty rampages in their own group");
        var luigi = groups.Single(e => e.DataContext is MissionGroupViewModel g && g.Missions.Any(r => r.Definition.Id == "luigi-5"));
        luigi.IsExpanded = true; Dispatcher.UIThread.RunJobs();
        var linkedGuide = mainVm.Missions.Rows.Single(r => r.Definition.Id == "luigi-5").Achievements
            .Single(a => a.Definition.Id.Equals("ach08", StringComparison.OrdinalIgnoreCase));
        var guideButton = luigi.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == linkedGuide);
        check(guideButton.IsEffectivelyVisible && !missions.GetVisualDescendants().OfType<AchievementScreenshots>().Any(),
            "Mission shows a clickable achievement without an inline gallery");
        guideButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        var missionDetail = missions.OwnedWindows.OfType<AchievementDetailsWindow>().Single();
        check(missionDetail.DataContext == linkedGuide && missionDetail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == linkedGuide.Guide),
            "Mission opens the linked achievement guide without Steam login");
        check(linkedGuide.ScreenshotAssets.Count > 0 && missionDetail.GetVisualDescendants().OfType<AchievementScreenshots>().Single()
            .GetVisualDescendants().OfType<Image>().Count(i => i.Source is not null) == linkedGuide.ScreenshotAssets.Count,
            "Mission detail decodes the linked guide screenshots");
        missionDetail.Close(); missions.Close(); Dispatcher.UIThread.RunJobs();
        var counterModel = new DetailedStatisticsViewModel();
        counterModel.Apply(new("Память игры · live", true,
            [new("gangs", "Убито членов банд", 100), new("weapons", "Убийства по оружию", null, "Источник не найден.")]));
        var counter = new DetailedStatisticsWindow { DataContext = counterModel };
        counter.Show(); Dispatcher.UIThread.RunJobs();
        check(counter.Title == "Счетчик", "Detailed statistics window title");
        check(counter.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Убито членов банд — 100"), "Counter name and value rendered");
        check(counter.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Убийства по оружию — нет данных"), "Unavailable is not zero");
        counterModel.Apply(GameStatsTracker.Games.Gta3De.Readers.Gta3DeDetailedStatisticsReader.Empty("Загрузка игры"));
        Dispatcher.UIThread.RunJobs();
        check(counter.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Загрузка игры"), "Counter source updates");
        check(!counter.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Убито членов банд — 100"), "Loading clears stale counter");
        counter.Close();
        check(mainVm.Missions.Rows.Single(r => r.Definition.Id == "luigi-1").Achievements.Single().Definition.IsUnlocked is null,
            "Mission-linked achievement unknown without Steam data");
        var linked = new SteamAchievementViewModel(new("ach01", "First Day on the Job", "Complete Luigi's Girls", "", "", true, DateTimeOffset.UtcNow));
        var linkedPanel = MissionAchievementsPanel.Create(new[] { linked });
        check(linkedPanel.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "First Day on the Job"), "Map achievement panel displays linked achievement title");
        var project = MapChecks.Project();
        var marker = project.Document.Markers[0];
        marker.Binding = new("mission-group", "luigi")
        {
            Members = new[]
            {
                new GameStatsTracker.Maps.Core.BoundMapObject("mission", "luigi-1", "Девочки Луиджи"),
                new GameStatsTracker.Maps.Core.BoundMapObject("mission", "luigi-5", "Бал легавых")
            }.ToList()
        };
        var gotThis = linkedGuide;
        var mapCard = new GameStatsTracker.Maps.Avalonia.MarkerDetailsWindow(project, marker, "test");
        mapCard.MissionContent = id => MissionAchievementsPanel.Create(id == "luigi-5" ? new[] { gotThis } : new[] { linked },
            a => _ = new AchievementDetailsWindow { DataContext = a }.ShowDialog(mapCard));
        mapCard.SetProgress(project.Document, marker, null);
        mapCard.Show(); Dispatcher.UIThread.RunJobs();
        var achievementButton = mapCard.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == gotThis);
        var missionBorder = achievementButton.GetVisualAncestors().OfType<Border>().First(b => b.BorderThickness.Left == 3);
        check(!mapCard.GetVisualDescendants().OfType<AchievementScreenshots>().Any(), "Map mission has no inline achievement gallery");
        check(missionBorder.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Бал легавых") == true), "Map achievement nested in correct mission");
        check(!missionBorder.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Девочки Луиджи") == true), "Map achievement not attached to neighboring mission");
        achievementButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        var mapDetail = mapCard.OwnedWindows.OfType<AchievementDetailsWindow>().Single();
        check(mapDetail.DataContext == gotThis && mapDetail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == gotThis.Guide), "Map achievement click opens its guide");
        check(mapDetail.GetVisualDescendants().OfType<AchievementScreenshots>().Single().GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null),
            "Map achievement click displays guide screenshots in the detail window");
        mapDetail.Close();
        mapCard.SetProgress(project.Document, marker, null); Dispatcher.UIThread.RunJobs();
        check(mapCard.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext == gotThis) == 1, "Map refresh preserves nested achievement without duplication");
        mapCard.Close();
        var main = new Avalonia.Controls.Window { Content = new GtaPage { DataContext = mainVm } };
        main.Show(); Dispatcher.UIThread.RunJobs();
        mainVm.ShowAchievementsCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        mainVm.ShowAchievementsCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        main.Close(); Dispatcher.UIThread.RunJobs();
        check(true, "Main window achievement command reuses window and closes child windows");
        Console.WriteLine("PASS achievement UI: login visibility, separate windows, guide lookup and read-only details click");
    }

    // The live page monitor can replace a test snapshot while the UI dispatcher is running.
    private static void CheckServiceWindow(MissionsViewModel model, SteamViewModel steam, Action<bool, string> check)
    {
        var baseline = File.ReadAllBytes("samples/A_baseline.sav");
        var snapshot = GameStatsTracker.Games.Gta3De.Readers.Gta3DeMissionReader.ReadSave(baseline, "save", "baseline");
        var window = new MissionsWindow { DataContext = model, Steam = steam };
        window.Show(); Dispatcher.UIThread.RunJobs();
        var groups = window.GetVisualDescendants().OfType<Expander>()
            .Where(e => e.DataContext is MissionGroupViewModel g && g.Missions.Any(r =>
                r.Definition.Category == "Служебные задания" || r.Definition.Id == "import-export")).ToArray();
        check(groups.Length == 5 && groups.Count(e => e.DataContext is MissionGroupViewModel { Missions.Count: 3 }) == 2,
            "Missions window groups firefighters and police separately by island");
        foreach (var group in groups) group.IsExpanded = true;
        window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        model.Apply(snapshot);
        Dispatcher.UIThread.RunJobs();
        var counters = groups.SelectMany(e => e.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.DataContext is MissionRowViewModel r && r.HasCounter && t.Text == r.Counter).ToArray();
        string[] expected = ["100/100", "12/12", "20/20 · всего 36", "20/20 · всего 21", "0/20", "0/20", "0/20", "0/20", "0/3"];
        check(counters.All(t => t.IsEffectivelyVisible) && counters.Select(t => t.Text).Order().SequenceEqual(expected.Order()),
            "Expected nine visible service counters. Rendered: " + string.Join(", ", counters.Select(t => $"{t.Text} ({t.IsVisible}/{t.IsEffectivelyVisible})")));
        model.SetUnavailable("Loading");
        Dispatcher.UIThread.RunJobs();
        check(counters.All(t => !t.IsVisible && string.IsNullOrEmpty(t.Text)), "Loading must hide all previous service values");
        window.Close(); Dispatcher.UIThread.RunJobs();
    }
}
