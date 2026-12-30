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
        check(((RouteRow)results.Items[1]!).ActionText.Contains("quest"), "Missing mission metadata falls back to stable ID");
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
}
