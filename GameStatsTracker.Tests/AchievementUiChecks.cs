using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Maps.Avalonia;

internal static class AchievementUiChecks
{
    public static void Run(Action<bool, string> check)
    {
        var palette = AchievementTag.All.ToDictionary(tag => tag.Id, tag => new AchievementTagBadge(tag.Id));
        check(palette.Values.All(b => b.BorderThickness == new Avalonia.Thickness(1) && b.Background is not null &&
            b.Child is TextBlock text && text.Foreground == b.BorderBrush), "Tags have a colored outline and matching text on a dark surface");
        var colors = palette.ToDictionary(p => p.Key, p => ((ISolidColorBrush)p.Value.BorderBrush!).Color);
        check(colors.Values.Distinct().Count() == palette.Count && !colors.Values.Contains(Colors.White), "Every known tag has its own accent");
        check(colors["story"] is { G: > 200, R: < 150 } && colors["missable"] is { R: > 230, G: > 200, B: < 120 },
            "Story is green and missable is yellow");

        var guides = new AchievementGuideCatalog();
        using (var stream = File.OpenRead("Modules/Gta3De/Project/achievements.json")) guides.Load(stream);
        check(guides.GetDescription(1546970, "ach01").Contains("Мисти"), "Bundled Luigi achievement guide");
        check(guides.GetAchievementsForMission(1546970, "luigi-1").Contains("ach01"), "Bundled Luigi mission achievement link");
        check(guides.GetDescription(1546970, "ach03").Contains("пока не добавлено"), "Empty achievement guide fallback");
        check(guides.GetDescription(123, "ach01").Contains("пока не добавлено"), "Guide app ID isolation");
        check(guides.GetDescription(1546970, "future-id").Contains("пока не добавлено"), "Unknown achievement supports details fallback");
        check(guides.GetTags(1546970, "ACH27") is ["collectible", "grind"] && guides.GetTags(409710, "ACH27").Count == 0,
            "Tags use case-insensitive achievement keys scoped by AppID");
        using (var old = new MemoryStream("{\"appId\":123,\"achievements\":{\"test\":\"guide\"}}"u8.ToArray())) guides.Load(old);
        check(guides.GetTags(123, "test").Count == 0, "Existing projects work without tags");
        bool invalid = false;
        try
        {
            using var stream = new MemoryStream("{\"appId\":123,\"achievements\":{},\"tags\":{\"test\":[\"online\",\"online\"]}}"u8.ToArray());
            guides.Load(stream);
        }
        catch (InvalidDataException) { invalid = true; }
        check(invalid && guides.GetDescription(123, "test") == "guide", "Invalid tags cannot replace a working guide catalogue");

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
        achievement.Tags = ["grind", "collectible"];
        vm.Achievements.Add(achievement);
        var unlocked = new SteamAchievementViewModel(new("ach02", "Second", "Find the secret", "", "", true, null)) { Tags = ["grind"] };
        var unknown = new SteamAchievementViewModel(new("ach03", "Third", "Last", "", "", null, null));
        vm.Achievements.Add(unlocked);
        vm.Achievements.Add(unknown);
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
        var rows = window.FindControl<ListBox>("RowsList")!;
        var detail = window.FindControl<AchievementDetailsView>("Details")!;
        check(rows.ItemCount == 0 && !detail.IsVisible && detail.DataContext is null, "Signed out list doesn't leak previous account data");
        vm.IsSignedIn = true; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 3 && detail.DataContext == achievement, "First row shows inline details on sign-in");
        rows.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
        check(detail.DataContext == unlocked && !window.OwnedWindows.Any(), "Changing selection reuses the same pane");
        rows.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
        check(detail.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Коллекционное"), "Localized tag visible in details");
        check(detail.GetVisualDescendants().OfType<ProgressBar>().Single().Value == 35, "Achievement detail progress rendered");
        var firstRow = (Control)rows.ContainerFromIndex(0)!;
        static string?[] Badges(Control parent) => parent.GetVisualDescendants().OfType<AchievementTagBadge>()
            .Where(b => b.IsEffectivelyVisible).Select(b => (b.Child as TextBlock)?.Text).ToArray();
        check(Badges(firstRow).Length == 0 && Badges(detail) is ["Гринд", "Коллекционное"],
            "Badges only in details, in authored order");
        achievement.Tags = []; Dispatcher.UIThread.RunJobs();
        check(Badges(firstRow).Length == 0 && Badges(detail).Length == 0, "Clearing tags clears both views");
        achievement.Tags = ["grind", "collectible"]; Dispatcher.UIThread.RunJobs();
        check(!firstRow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == achievement.Definition.Description && t.IsEffectivelyVisible) &&
            detail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == achievement.Definition.Description),
            "Steam condition is in details only");
        var bar = firstRow.GetVisualDescendants().OfType<AchievementProgressBar>().Single();
        bool Counter(string text) => bar.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible);
        achievement.ApplyStatistic(new("jumps", 20), 14, "live"); Dispatcher.UIThread.RunJobs();
        check(Counter("14/20") && bar.GetVisualDescendants().OfType<ProgressBar>().Single().Value == 70, "List bar displays a live counter");
        achievement.ApplyStatistic(new("jumps", 20), null, "loading"); Dispatcher.UIThread.RunJobs();
        check(Counter("—/20"), "Unavailable reading isn't shown as zero");
        achievement.ApplyStatistic(null, null, ""); Dispatcher.UIThread.RunJobs();
        check(!bar.IsVisible && achievement.StatisticCounter == "", "No bar without a binding");
        achievement.ApplyStatistic(new("jumps", 20), 25, "save"); Dispatcher.UIThread.RunJobs();
        check(Counter("20/20"), "List counter caps at the goal");
        check(detail.GetVisualDescendants().OfType<ProgressBar>().Single().Value == 100, "Open achievement progress updates");
        check(detail.DataContext == achievement, "Achievement click opens correct details");
        check(detail.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == achievement.Guide), "Read-only developer guide displayed");
        check(!detail.GetVisualDescendants().OfType<TextBox>().Any(), "Consumer achievement details contain no editor");
        var search = window.FindControl<TextBox>("Search")!;
        var status = window.FindControl<ComboBox>("StatusFilter")!;
        var guideFilter = window.FindControl<ComboBox>("GuideFilter")!;
        var tagFilter = window.FindControl<AchievementTagFilter>("TagFilter")!;
        var filterContent = (Control)((Flyout)((Button)tagFilter.Content!).Flyout!).Content!;
        CheckBox Tag(string title) => filterContent.GetLogicalDescendants().OfType<CheckBox>().Single(b => b.Content?.ToString() == title);
        check(Tag("Сюжетное").ContentTemplate?.Build("Сюжетное") is AchievementTagBadge story &&
            story.BorderBrush == palette["story"].BorderBrush, "Tag filter uses the shared badge palette");
        Tag("Гринд").IsChecked = true;
        check(rows.ItemCount == 2 && rows.SelectedItem == achievement, "First tag filters while preserving matching selection");
        Tag("Коллекционное").IsChecked = true;
        check(rows.ItemCount == 1 && rows.SelectedItem == achievement, "Multiple selected tags all have to match");
        status.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 0 && detail.DataContext is null && !detail.IsVisible, "No stale details on empty intersection");
        status.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 1 && detail.DataContext == achievement, "Unknown progress is distinct from locked");
        Tag("Без тегов").IsChecked = true;
        status.SelectedIndex = 3; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 1 && detail.DataContext == unknown && Tag("Гринд").IsChecked == false, "Untagged filter clears selected tags");
        window.FindControl<Button>("ResetFilters")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 3 && !tagFilter.IsActive && rows.SelectedItem == unknown, "Reset restores rows and retains current selection");
        var replacement = new SteamAchievementViewModel(new("ACH03", "Third refreshed", "Last", "", "", null, null));
        vm.Achievements[2] = replacement;
        vm.LoadMapContent(MapChecks.Project()); Dispatcher.UIThread.RunJobs();
        check(rows.SelectedItem == replacement && detail.DataContext == replacement, "Reload follows the same API name across casing changes");
        guideFilter.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 1 && rows.SelectedItem == achievement, "Missing guide message isn't counted as an authored guide");
        guideFilter.SelectedIndex = 2;
        search.Text = "  secRET  "; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 1 && rows.SelectedItem == unlocked, "Search by condition and guide filter combine");
        search.Text = "ACH03"; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 1 && rows.SelectedItem == replacement, "Search by API name");
        vm.IsSignedIn = false; Dispatcher.UIThread.RunJobs();
        check(rows.ItemCount == 0 && detail.DataContext is null, "Signing out clears inline progress while filtering");
        window.Close(); Dispatcher.UIThread.RunJobs();

        var gameProject = GameStatsTracker.SDK.GameProject.Read("Modules/Gta3De/Project/game.gstproj");
        CheckServiceWindow(new MissionsViewModel(gameProject.Catalog), vm, check);

        // Use the test account directory for the whole page, including its asynchronous Steam initialization.
        using var mainVm = new GtaPageModel(new(gameProject,
            "Modules/Gta3De/Project", directory, new(), () => {}, _ => {}), steamStorageDirectory: directory);
        var streetSweeper = mainVm.Steam.GetAchievement("ach06");
        var bundled = mainVm.Steam.GetBrowserRows();
        AchievementRouteChecks.Run(mainVm.Steam, directory, check);
        check(bundled.Count == 29 && bundled.All(a => a.Definition.IsUnlocked is null) && mainVm.Steam.Achievements.Count == 0,
            "Bundled achievements available for browsing without simulating a Steam profile");
        check(streetSweeper.Tags is ["grind"], "Older map inherits project tags");
        using (var local = new SteamViewModel(storageDirectory: directory, appId: 1546970, gameDirectory: "Modules/Gta3De/Project"))
        {
            var tagged = MapChecks.Project();
            tagged.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "ACH27", Title = "Packages", Tags = ["dlc"] });
            local.LoadMapContent(tagged);
            var item = local.GetAchievement("ach27");
            check(item.Tags is ["dlc"], "Map tags replace inherited project tags");
            tagged.Document.AchievementGuides[0].Tags = [];
            local.LoadMapContent(tagged);
            check(!item.HasTags, "Explicitly emptied tags stay empty on map reload");
        }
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

        var embedded = new AchievementsWindow { DataContext = mainVm.Steam };
        main.Content = GameStatsTracker.SDK.GameNavigation.Embed(embedded);
        Dispatcher.UIThread.RunJobs();
        check(main.GetVisualDescendants().OfType<AchievementDetailsView>().Any() && !main.OwnedWindows.Any(), "Achievement pane embedded without owned windows");
        embedded.Close();
        main.Close(); Dispatcher.UIThread.RunJobs();

        var shell = new MainWindow();
        shell.Show();
        var host = new MainWindowViewModel { IsGamesPage = false, IsGameDetailsPage = true };
        shell.DataContext = host;
        var menu = shell.FindControl<StackPanel>("SectionMenu")!;
        var profile = shell.FindControl<Border>("SteamPanel")!;
        check(profile.IsEffectivelyVisible && !host.HasSteam && profile.GetVisualDescendants().OfType<Button>()
            .Any(b => b.Command == host.SteamProfile.SignInCommand || b.Command == host.SteamProfile.SignOutCommand),
            "Steam account available independently of game support");
        void ClickSection(string id)
        {
            var button = menu.Children.OfType<Button>().Single(b => Equals(b.Tag, id));
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var visible = shell.FindControl<Grid>("Deck")!.Children.Single(c => c.IsVisible);
            check(!shell.OwnedWindows.Any() && shell.FindControl<TextBlock>("SectionTitle")!.Text != "" &&
                (id == "overview" ? visible is ScrollViewer : visible is ContentControl { Content: Control }) &&
                visible.Bounds.Width > 0 && visible.Bounds.Height > 0,
                "Main window hosts game section: " + id);
            if (id == "map")
            {
                var map = visible.GetVisualDescendants().OfType<MapView>().Single();
                check(map.IsEffectivelyVisible && map.Bounds.Width > 300 && map.Bounds.Height > 300, "Embedded map is sized");
            }
        }
        using (var gta = new GtaModule())
        {
            gta.Start(new(gameProject, "Modules/Gta3De/Project", directory, new(), () => { }, _ => { }));
            host.GameTitle = gameProject.Title;
            host.GameContent = gta.Page;
            Dispatcher.UIThread.RunJobs();
            check(menu.Children.OfType<Button>().Select(b => b.Tag).SequenceEqual(new object[]
                { "overview", "statistics", "missions", "packages", "achievements", "overlay", "map" }), "GTA sidebar is populated by the game module");
            ClickSection("overlay");
            check(shell.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "RadarCategory").ItemCount == 6,
                "GTA radar has the five categories and combined mode");
            foreach (var id in new[] { "missions", "statistics", "packages", "achievements", "map", "overview" }) ClickSection(id);
            check(gta.Page.IsEffectivelyVisible, "GTA overview restored");
            host.GameContent = null;
        }
        using (var bio = new BioShockPage(new(), gameDirectory: directory))
        {
            host.GameTitle = "BioShock";
            host.GameContent = bio;
            Dispatcher.UIThread.RunJobs();
            check(menu.Children.OfType<Button>().Select(b => b.Tag).SequenceEqual(new object[]
                { "overview", "quests", "diaries", "achievements" }), "BioShock sidebar replaces GTA and omits missing map");
            ClickSection("diaries"); ClickSection("overview");
            host.GameContent = null;
        }
        host.ShowGamesCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        check(profile.IsEffectivelyVisible && menu.Children.Count == 0, "Steam profile remains above settings in library");
        shell.Close(); Dispatcher.UIThread.RunJobs();

        Console.WriteLine("PASS achievement UI: inline details, status/guide/tag filters, search, offline and map guides");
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
