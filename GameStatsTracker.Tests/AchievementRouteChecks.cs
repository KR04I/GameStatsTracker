using Avalonia.Headless;
using GameStatsTracker.Core.Statistics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Core;
using GameStatsTracker.Desktop.Localization;

internal static class AchievementRouteChecks
{
    private static void Flush() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Flush();
    }

    public static void Run(SteamViewModel steam, string directory, Action<bool, string> check)
    {
        var routes = steam.Routes;
        var source = steam.GetBrowserRows();
        var ids = source.Select(r => r.Definition.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        check(routes is { DefaultId: "islands", Items.Count: 2 } && routes.Items.All(r =>
            ids.SetEquals(r.Stages.SelectMany(s => s.Entries).Select(e => e.Id))), "Both GTA routes cover the real 29-achievement catalog");
        Languages.Initialize(directory, allowModels: false);
        var gta = new AchievementsWindow { DataContext = steam };
        gta.Show(); Flush();
        var list = gta.FindControl<ListBox>("RowsList")!;
        var details = gta.FindControl<AchievementDetailsView>("Details")!;
        var group = gta.FindControl<ComboBox>("RoutePicker")!;
        var sort = gta.FindControl<ComboBox>("SortPicker")!;
        var search = gta.FindControl<TextBox>("Search")!;
        var total = gta.FindControl<TextBlock>("ResultCount")!;
        check(group.SelectedIndex == 1 && sort.SelectedIndex == (int)AchievementOrder.Recommended &&
            list.Items.OfType<RouteHeader>().Count() == 5 && list.Items.OfType<RouteHeader>().All(h => !h.Known && h.Count.StartsWith("—/")),
            "Default route and offline stage counts");
        check(list.SelectedItem is RouteRow { Entry.Id: "ach01" } && details.DataContext == source.First(a => a.Definition.Id.Equals("ach01", StringComparison.OrdinalIgnoreCase)) &&
            list.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Первый день на работе" && t.IsEffectivelyVisible),
            "Grouped default selects and renders an achievement, skipping the stage header");
        check(list.Items.OfType<RouteRow>().Single(r => r.Entry?.Id == "ach05").ActionText.Contains("Переполох в Чайна-Тауне"),
            "Last chance shows the mission name from the game catalog");
        search.Text = "ACH20"; Flush();
        var steps = list.Items.OfType<RouteRow>().ToArray();
        check(steps.Select(x => x.Entry!.Action).SequenceEqual(["start", "continue", "finish"]) && steps.Select(x => x.Achievement).Distinct().Count() == 1 &&
            total.Text == "Показано: 1 из 29" && list.ItemCount == 6, "Three RC steps share one row and one filtered total");
        list.SelectedItem = steps[1]; Flush();
        check(gta.FindControl<SelectableTextBlock>("StageNote")!.Text!.Contains("Casino Calamity") && details.DataContext == steps[0].Achievement,
            "Changing stage updates only the step, with one shared guide");
        var settings = new LanguageSettingsWindow();
        settings.Show(); Flush();
        var picker = settings.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "LanguagePicker");
        var apply = settings.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ApplyLanguage");
        picker.SelectedIndex = 1; Click(apply);
        check(list.SelectedItem is RouteRow { ActionText: "Continue", Header.Id: "staunton" } && group.SelectedItem!.ToString() == "By island",
            "Switching route language preserves the selected occurrence");
        check(gta.Title == "Steam achievements" && settings.Title == "Settings" && search.PlaceholderText == "Search name, ID or requirement" &&
            total.Text == "Showing 1 of 29" && search.Text == "ACH20", $"Global language: {gta.Title}, {settings.Title}, {search.PlaceholderText}, {total.Text}, {search.Text}");
        check(gta.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Man Toyz") &&
            settings.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Apply"), "Selected route and buttons display English");
        check(TrackerLanguage.SteamName == "english" && File.ReadAllText(Path.Combine(directory, "language.txt")) == "en", "Global language persisted and shared with Steam");
        search.Text = "Man Toyz"; Flush();
        check(list.ItemCount == 6, "Search recognizes translated achievement names");
        search.Text = "ACH20"; Flush();
        picker.SelectedIndex = 0; Click(apply);
        check(settings.Title == "Настройки" && search.PlaceholderText == "Поиск по названию, ID или условию" &&
            list.SelectedItem is RouteRow { ActionText: "Продолжить" } && total.Text == "Показано: 1 из 29", "Russian source restored without closing windows");
        settings.Close(); Flush();
        Button Portland() => list.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is RouteHeader { Id: "portland" });
        Click(Portland());
        check(list.ItemCount == 5 && list.Items[0] is RouteHeader { Collapsed: true } && list.SelectedItem is RouteRow { Header.Id: "staunton" },
            "Folding one stage preserves a different selected occurrence");
        Click(Portland());
        check(list.ItemCount == 6, "Expanding a stage restores its matching rows");
        group.SelectedIndex = 2; Flush();
        check(list.ItemCount == 2 && list.SelectedItem is RouteRow { Header.Id: "exploration" }, "Switching route preserves search and achievement ID");
        group.SelectedIndex = 0; Flush();
        check(list.ItemCount == 1 && list.SelectedItem == steps[0].Achievement, "Ungrouped mode de-duplicates multi-stage achievements");
        search.Text = ""; Flush();
        check(list.ItemCount == 29 && list.SelectedItem == steps[0].Achievement, "Flat list keeps its selection after clearing search");
        gta.Close(); Flush();
        CheckIslandSteps(directory, check);

        // A catalog can supply a Steam URL even if the matching map guide has no embedded icon.
        var iconGame = Directory.CreateDirectory(Path.Combine(directory, "icon-test")).FullName;
        File.WriteAllText(Path.Combine(iconGame, "achievements.json"), """
            {"appId":123,"achievements":{"one":"guide"},"definitions":{"one":{"id":"one","title":"One","description":"Unlock",
              "iconUrl":"https://shared.fastly.steamstatic.com/community_assets/images/apps/123/test.png","grayIconUrl":""}}}
            """);
        var images = new SteamCatalogChecks.Handler(_ => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(MapChecks.Png) });
        using (var client = new HttpClient(images))
        using (var offline = new SteamViewModel(storageDirectory: directory, appId: 123, gameDirectory: iconGame, http: client))
        {
            var map = MapChecks.Project();
            map.Document.AchievementGuides.Add(new() { AppId = 123, Id = "ONE", Title = "One" });
            offline.LoadMapContent(map);
            var icons = new AchievementsWindow { DataContext = offline };
            icons.Show(); Flush();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (offline.GetAchievement("one").Icon is null && watch.Elapsed < TimeSpan.FromSeconds(4)) { Flush(); Thread.Sleep(10); }
            check(images.Calls == 1 && offline.GetAchievement("one").Icon is not null && !offline.IsSignedIn && offline.Achievements.Count == 0,
                "Signed-out catalog fills missing map icon from the project's Steam URL without personal progress");
            icons.Close(); Flush();
        }

        var sample = new AchievementRoutes { DefaultId = "route", Items = [new() { Id = "route", Title = "Глава", Stages = [
            new() { Id = "first", Title = "Лес", Entries = [new() { Id = "B", Action = "start" }, new() { Id = "a", Action = "last_chance", MissionId = "quest" }] },
            new() { Id = "last", Title = "Город", Entries = [new() { Id = "b", Action = "finish" }] }
        ] }] };
        sample.Validate();
        var old = sample.Clone();
        old.Items[0].TitleEn = "Chapter"; old.Items[0].Stages[0].TitleEn = "Forest";
        old.Items[0].Stages[0].Entries[0].Note = "Ищите"; old.Items[0].Stages[0].Entries[0].NoteEn = "Search";
        var revised = old.Clone();
        revised.Items[0].Title = "Новое название"; revised.Items[0].Stages[0].Entries[0].Note = "Соберите";
        revised.RetainMatchingTranslations(old);
        check(revised.Items[0].TitleEn is null && revised.Items[0].Stages[0].TitleEn == "Forest" && revised.Items[0].Stages[0].Entries[0].NoteEn is null,
            "Legacy translations retained only for unchanged source text");
        var moved = old.Clone();
        var originalStage = moved.Items[0].Stages[0];
        originalStage.Id = "new-location";
        moved.RetainMatchingTranslations(old);
        check(originalStage.Entries[0].NoteEn == "Search", "Moving an unchanged step preserves its unambiguous legacy translation");
        void Invalid(Action<AchievementRoutes> edit, string reason)
        {
            var bad = sample.Clone(); edit(bad);
            try { bad.Validate(); check(false, reason); }
            catch (InvalidDataException) { check(true, reason); }
        }
        Invalid(r => r.DefaultId = "none", "Missing default route rejected");
        Invalid(r => r.Items[0].Stages[1].Id = "first", "Duplicate stage IDs rejected");
        Invalid(r => r.Items[0].Stages[0].Entries.Add(new() { Id = "b" }), "Duplicate IDs within a stage rejected across casing");
        Invalid(r => r.Items[0].Stages[0].Entries[0].Action = "unsupported", "Unknown action rejected");
        Invalid(r => r.Items[0].Stages[1].Entries[0].NoteEn = new string('x', 2001), "Translation length checked");
        var project = MapChecks.Project();
        project.Document.AchievementRoutes[123] = sample;
        var clone = project.Document.Clone();
        clone.AchievementRoutes[123].Items[0].Title = "Копия";
        check(sample.Items[0].Title == "Глава", "Route history uses isolated copies");
        using var http = new HttpClient(new SteamCatalogChecks.Handler(request =>
        {
            check(request.RequestUri!.Query == "?gameid=123", "Rarity requests carry only AppID");
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"achievementpercentages":{"achievements":[{"name":"b","percent":0.5},{"name":"A","percent":54},{"name":"c","percent":200}]}}""") };
        }));
        using var vm = new SteamViewModel(storageDirectory: directory, appId: 123, http: http);
        vm.LoadMapContent(project);
        var a = new SteamAchievementViewModel(new("A", "Бета", "", "", "", true, DateTimeOffset.UtcNow));
        var b = new SteamAchievementViewModel(new("B", "Гамма", "", "", "", false, null));
        var c = new SteamAchievementViewModel(new("C", "Альфа", "", "", "", null, null));
        vm.Achievements.Add(a); vm.Achievements.Add(b); vm.Achievements.Add(c); vm.IsSignedIn = true;
        var w = new AchievementsWindow { DataContext = vm };
        w.Show(); Flush();
        var results = w.FindControl<ListBox>("RowsList")!;
        check(results.Items.OfType<RouteHeader>().Select(h => h.Count).SequenceEqual(["1/2", "0/1", "—/1"]) &&
            results.Items.OfType<RouteRow>().Last() is { Header.Title: "Без привязки", Entry: null }, "Confirmed stage counts and unassigned group");
        var sorter = w.FindControl<ComboBox>("SortPicker")!;
        sorter.SelectedIndex = (int)AchievementOrder.Missable; Flush();
        check(results.Items[1] is RouteRow { Entry.Id: "a" }, "Last chance entries sort as missable without requiring a tag");
        check(results.Items[1] is RouteRow { ShowWarning: true, Completed: true }, "Last chance still visible on an earned achievement");
        check(!((RouteRow)results.Items[1]!).ActionText.Contains("quest"), "Missing mission metadata does not expose internal ID");
        w.FindControl<ComboBox>("StatusFilter")!.SelectedIndex = 2; Flush();
        check(results.ItemCount == 4 && results.Items.OfType<RouteRow>().All(r => r.Achievement == b), "Status filters apply before grouping");
        Click(w.FindControl<Button>("ResetFilters")!);
        w.FindControl<ComboBox>("RoutePicker")!.SelectedIndex = 0; Flush();
        void Ordered(AchievementOrder order, params SteamAchievementViewModel[] expected)
        {
            sorter.SelectedIndex = (int)order; Flush();
            check(results.Items.OfType<SteamAchievementViewModel>().SequenceEqual(expected), "Flat achievement sort: " + order);
        }
        Ordered(AchievementOrder.Original, a, b, c);
        Ordered(AchievementOrder.Recommended, a, b, c);
        Ordered(AchievementOrder.Title, c, a, b);
        Ordered(AchievementOrder.Locked, b, c, a);
        Ordered(AchievementOrder.Date, a, b, c);
        a.ApplyStatistic(new("a", 100), 0, ""); b.ApplyStatistic(new("b", 100), 50, "");
        Ordered(AchievementOrder.Progress, b, a, c);
        Ordered(AchievementOrder.Rarity, b, a, c);
        vm.IsSignedIn = false; Flush();
        check(results.ItemCount == 0 && w.FindControl<AchievementDetailsView>("Details")!.DataContext is null, "No personal rows or selected details after sign-out");
        w.Close(); Flush();
        using var inherited = new SteamViewModel(storageDirectory: directory, gameDirectory: "Modules/Gta3De/Project", appId: 1546970);
        inherited.LoadMapContent(project);
        check(inherited.Routes.Items.Count == 2, "Other AppID cannot override project routes");
        project.Document.AchievementRoutes[1546970] = new(); inherited.LoadMapContent(project);
        check(inherited.Routes.Items.Count == 0, "Explicit map override clears project routes");
        project.Document.AchievementRoutes.Remove(1546970); inherited.LoadMapContent(project);
        check(inherited.Routes.Items.Count == 2, "Removing a map override restores the project route on reload");
        Console.WriteLine("PASS achievement routes: grouped and flat views, counters, filters, localization, validation and sorting");
    }
    private static void CheckIslandSteps(string directory, Action<bool, string> check)
    {
        using var steam = new SteamViewModel(storageDirectory: directory, appId: 1546970,
            gameDirectory: "Modules/Gta3De/Project", gameId: "gta3-de");
        var original = steam.GetBrowserRows().Single(a => a.Definition.Id.Equals("ach11", StringComparison.OrdinalIgnoreCase));
        var states = new Dictionary<GameObjectKey, GameObjectStatus>();
        states[new("mission", "rc-1")] = GameObjectStatus.Completed;
        states[new("mission", "rc-2")] = GameObjectStatus.Available;
        states[new("mission", "rc-3")] = GameObjectStatus.Completed;
        states[new("mission", "rc-4")] = GameObjectStatus.Available;
        var statistics = new Dictionary<string, decimal?>
        {
            ["mission:firefighter-portland"] = 36, ["mission:vigilante-portland"] = 19,
            ["mission:firefighter-staunton"] = 20, ["mission:vigilante-staunton"] = 27,
            ["mission:firefighter-shoreside"] = 1, ["mission:vigilante-shoreside"] = 0,
            ["mission:paramedic"] = 8
        };
        var portland = new HashSet<int> { 1, 2, 3, 5, 6, 7, 10, 11 };
        for (int i = 1; i <= 20; i++) states[new("mission", "jump-" + i)] = portland.Contains(i) || i == 4 ? GameObjectStatus.Completed : GameObjectStatus.Available;
        for (int i = 1; i <= 100; i++) states[new("hidden-package", i.ToString())] = i <= 68 ? GameObjectStatus.Completed : GameObjectStatus.Available;
        void Publish() => steam.ApplyRouteProgress(GtaIslandProgress.Read(GameStateSnapshot.Create("gta3-de", "test", "save", StatisticsAvailability.Ready, "", states) with { Statistics = statistics }));
        Publish();
        var window = new AchievementsWindow { DataContext = steam, Width = 1180, Height = 790 };
        window.Show(); Dispatcher.UIThread.RunJobs();
        var list = window.FindControl<ListBox>("RowsList")!;
        var search = window.FindControl<TextBox>("Search")!;
        RouteRow Step(string stage, string id) => list.Items.OfType<RouteRow>().Single(r => r.Header.Id == stage && r.Entry!.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        var panel = window.FindControl<TextBlock>("LocalSummary")!;
        list.SelectedItem = Step("portland", "ach20"); Flush();
        check(Step("portland", "ach20").Local is { Done: 1, Total: 2 } && Step("staunton", "ach20").Completed &&
            !Step("shoreside", "ach20").Completed && panel.Text!.Contains("2/4"), "RC Toyz uses stable IDs by island and counts each mission once");
        states[new("mission", "rc-2")] = GameObjectStatus.Completed;
        Publish(); Flush();
        check(Step("portland", "ach20").Completed && panel.Text!.Contains("3/4"), "Man Toyz updates on the second Portland mission");
        list.SelectedItem = Step("portland", "ach26"); Flush();
        var selected = list.SelectedItem;
        Publish(); Flush();
        check(ReferenceEquals(list.SelectedItem, selected), "Polling unchanged objectives keeps the same row");
        check(Step("portland", "ach26").Local is { Done: 39, Total: 40, Completed: false } &&
            Step("staunton", "ach26").Completed && Step("shoreside", "ach26").Local?.Done == 1,
            "Fires and criminals are independently capped at 20 for each island");
        check(panel.Text!.Contains("Пожары 20/20 · Преступники 19/20") && panel.Text.Split("8/12").Length == 2,
            "Individual service counters and one global paramedic target");
        statistics["mission:paramedic"] = 12;
        statistics["mission:vigilante-portland"] = 20;
        statistics["mission:firefighter-shoreside"] = null;
        Publish(); Flush();
        check(panel.Text!.Contains("12/12  ✓") && Step("portland", "ach26").Completed &&
            Step("shoreside", "ach26").Local?.Counter == "—/40" && panel.Text.Contains("Пожары —/20 · Преступники 0/20"),
            "Missing service data affects only the corresponding objective");
        check(Step("portland", "ach11").Local is { Done: 8, Total: 8, Completed: true } &&
            Step("staunton", "ach11").Local is { Done: 1, Total: 4 } && Step("shoreside", "ach11").Local is { Done: 0, Total: 8 },
            "Individual jump flags determine the correct island independently of numbering");
        check(Step("portland", "ach27").Local is { Done: 33, Total: 33, Completed: true } &&
            Step("staunton", "ach27").Local is { Done: 35, Total: 36 } && Step("shoreside", "ach27").Local is { Done: 0, Total: 31 },
            "Packages are grouped by game ID even when map links are missing");
        list.SelectedItem = Step("portland", "ach11"); Dispatcher.UIThread.RunJobs();
        var summary = window.FindControl<TextBlock>("LocalSummary")!;
        check(Step("portland", "ach11") is { Symbol: "✓", Completed: true } &&
            !window.FindControl<SelectableTextBlock>("StageNote")!.IsVisible,
            "Completed local step shows a check and hides the instruction to do it again");
        check(summary.IsVisible && summary.Text!.Contains("9/20") && summary.Text.Contains("8/8") && original.ConfirmedUnlock == null,
            "Island completion is visible without affecting Steam");
        search.Text = "ach11"; Dispatcher.UIThread.RunJobs();
        check(list.Items.OfType<RouteHeader>().Select(h => h.Count).SequenceEqual(["1/1", "0/1", "0/1"]), "Filtered island counters use local completion");
        states[new("mission", "jump-10")] = GameObjectStatus.Available;
        Publish(); Dispatcher.UIThread.RunJobs();
        check(Step("portland", "ach11").Local is { Done: 7, Completed: false } && summary.Text!.Contains("7/8"), "Loading an earlier save updates the open card and stage");
        check(window.FindControl<SelectableTextBlock>("StageNote")!.IsVisible && Step("portland", "ach11").Symbol == "○",
            "Unfinished step restores the local instruction and open circle");
        states.Remove(new("mission", "jump-4"));
        Publish(); Dispatcher.UIThread.RunJobs();
        check(Step("staunton", "ach11").Local is { Done: null, Counter: "—/4" } && Step("portland", "ach11").Local!.Done == 7,
            "Missing jump flag invalidates only its own island");
        foreach (var key in states.Keys.ToArray()) states[key] = GameObjectStatus.Completed;
        states[new("mission", "jump-4")] = GameObjectStatus.Completed;
        Publish(); Dispatcher.UIThread.RunJobs();
        check(list.Items.OfType<RouteHeader>().All(h => h.Count == "1/1") && summary.Text!.Contains("20/20") && original.ConfirmedUnlock == null,
            "Last island is a local goal even when Steam is unavailable");
        search.Text = "ach27"; Dispatcher.UIThread.RunJobs();
        check(list.Items.OfType<RouteRow>().All(r => r.Local?.Completed == true) && summary.Text!.Contains("100/100"), "All 100 packages counted once");
        steam.ApplyRouteProgress(GtaIslandProgress.Read(null)); Dispatcher.UIThread.RunJobs();
        check(list.Items.OfType<RouteRow>().All(r => r.Local?.Completed == null) && summary.Text!.Contains("—/100"), "Unavailable snapshot clears stale checks");
        search.Text = ""; Dispatcher.UIThread.RunJobs();
        var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var stages = list.Items.OfType<RouteHeader>().Select(h => h.Id).ToArray();
        for (int cycle = 0; cycle < 2; cycle++)
        {
            foreach (string stage in stages.Reverse())
            {
                var header = list.Items.OfType<RouteHeader>().Single(h => h.Id == stage);
                list.ScrollIntoView(header); Dispatcher.UIThread.RunJobs();
                var button = list.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.DataContext, header));
                var point = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, Avalonia.Input.MouseButton.Left);
                window.MouseUp(point, Avalonia.Input.MouseButton.Left); Dispatcher.UIThread.RunJobs();
                check(list.Items.OfType<RouteHeader>().Single(h => h.Id == stage).Collapsed, "Single pointer click folds " + stage);
            }
            check(list.ItemCount == stages.Length && scroll.Offset.Y < 1 &&
                Avalonia.VisualExtensions.TranslatePoint((Control)list.ContainerFromIndex(0)!, default, scroll)!.Value.Y < 10,
                "No empty space above headers after collapsing from the bottom");
            foreach (string stage in stages)
            {
                var header = list.Items.OfType<RouteHeader>().Single(h => h.Id == stage);
                var button = list.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.DataContext, header));
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                check(!list.Items.OfType<RouteHeader>().Single(h => h.Id == stage).Collapsed, "Stage reopens: " + stage);
            }
        }
        window.Close(); Dispatcher.UIThread.RunJobs();
        var earned = new SteamAchievementViewModel(new("ACH08", "Got This Figured Out", "", "", "", true, DateTimeOffset.UtcNow)) { Tags = ["missable"] };
        steam.SetRouteMissionTitles(new Dictionary<string, string> { ["luigi-5"] = "Бал легавых" });
        steam.Achievements.Add(earned);
        steam.IsSignedIn = true;
        var signedIn = new AchievementsWindow { DataContext = steam };
        signedIn.Show(); Flush();
        var signedList = signedIn.FindControl<ListBox>("RowsList")!;
        bool Visible(string text) => signedList.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
        check(Visible("✓") && Visible("⚠") && Visible("До задания: Бал легавых"), "Earned Got This Figured Out still shows the warning and mission title");
        signedIn.FindControl<ComboBox>("RoutePicker")!.SelectedIndex = 0; Flush();
        check(Visible("✓") && Visible("⚠") && Visible("Пропускаемое"), "Earned missable is marked in flat mode too");
        signedIn.Close(); Flush();
    }
}
