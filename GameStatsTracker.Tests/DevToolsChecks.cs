using System.Text;
using System.Net;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.DevTools;

internal static class DevToolsChecks
{
    public static void Run(Action<bool, string> check)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "devtools-test-" + Guid.NewGuid().ToString("N"));
        var store = new AchievementGuideStore(directory);
        try
        {
            store.Save(1546970, "ach01", "Первое описание\nНовая строка");
            store.Save(1546970, "ach02", "Второе описание");
            store.Save(1546970, "ach01", "Первое описание", ["luigi-1", "joey-1"]);
            check(store.Read(1546970).MissionLinks["ach01"].SequenceEqual(new[] { "luigi-1", "joey-1" }), "DevTools mission links roundtrip");
            check(store.Read(1546970).Achievements.Count == 2, "DevTools save preserves other guides");
            store.Save(1546970, "ach01", "Обновлено");
            check(store.Read(1546970).Achievements["ach02"] == "Второе описание", "DevTools single achievement update");
            var catalog = new AchievementGuideCatalog();
            using (var stream = File.OpenRead(store.GetPath(1546970))) catalog.Load(stream);
            check(catalog.GetDescription(1546970, "ach01") == "Обновлено", "Developer saved JSON readable by consumer catalogue");
            check(catalog.GetAchievementsForMission(1546970, "luigi-1").SequenceEqual(new[] { "ach01" }), "Mission lookup uses stable IDs");
            check(catalog.GetAchievementsForMission(123, "luigi-1").Count == 0, "Mission link app isolation");
            check(store.Read(1546970).MissionLinks["ach01"].Length == 2, "Description-only update preserves mission links");
            check(store.Read(123).Achievements.Count == 0, "DevTools per-game isolation");
            store.Save(1546970, "ach01", "progress", statistic: new("jumps", 20), updateStatistic: true);
            store.Save(1546970, "ach02", "other");
            using (var stream = File.OpenRead(store.GetPath(1546970))) catalog.Load(stream);
            check(catalog.GetStatisticBinding(1546970, "ach01") == new AchievementStatisticBinding("jumps", 20), "Statistic binding roundtrip and preservation");
            check(catalog.GetStatisticBinding(409710, "ach01") is null, "Statistic app isolation");
            string before = File.ReadAllText(store.GetPath(1546970));
            bool badTarget = false;
            try { store.Save(1546970, "ach01", "bad", statistic: new("jumps", 0), updateStatistic: true); }
            catch (InvalidDataException) { badTarget = true; }
            check(badTarget && File.ReadAllText(store.GetPath(1546970)) == before, "Invalid target does not overwrite file");
            store.Save(1546970, "ach01", "removed", statistic: null, updateStatistic: true);
            check(!store.Read(1546970).StatisticLinks.ContainsKey("ach01"), "Statistic unlink");
            var definition = new SteamAchievement("bio-test", "Название Steam", "Условие Steam", "", "", true, DateTimeOffset.UtcNow);
            store.Save(409710, "bio-test", "Руководство", ["GettoHigherGround"], screenshots: ["images/test.png"], definition: definition);
            using (var stream = File.OpenRead(store.GetPath(409710))) catalog.Load(stream);
            check(catalog.GetScreenshots(409710, "bio-test").Single() == "images/test.png" &&
                catalog.GetDefinition(409710, "bio-test") is { Title: "Название Steam", IsUnlocked: null, UnlockedAt: null },
                "Achievement media and metadata survive save without personal progress");
            check(catalog.GetAchievementsForMission(409710, "GettoHigherGround").Single() == "bio-test", "BioShock quest achievement link");
            check(catalog.GetDescription(409710, "BIO-TEST") == "Руководство" &&
                catalog.GetDefinition(409710, "BIO-TEST")?.Title == "Название Steam" &&
                catalog.GetScreenshots(409710, "BIO-TEST").Single() == "images/test.png",
                "Web API and Community ID casing must not detach developer text or screenshots");
            store.Save(409710, "bio-test", "Обновлённое руководство");
            check(store.Read(409710).Screenshots["bio-test"].Length == 1, "Guide edits preserve screenshots");
            bool badMedia = false;
            try { store.Save(409710, "bio-test", "bad", screenshots: ["images/../escape.png"]); }
            catch (InvalidDataException) { badMedia = true; }
            check(badMedia && store.Read(409710).Achievements["bio-test"] == "Обновлённое руководство", "Unsafe screenshot path rejected atomically");
            string screenshotSource = Path.Combine(directory, "source.png");
            File.WriteAllBytes(screenshotSource, MapChecks.Png);
            string importedScreenshot = store.ImportScreenshot(screenshotSource);
            check(AchievementGuideCatalog.IsScreenshotPath(importedScreenshot) &&
                File.ReadAllBytes(Path.Combine(directory, importedScreenshot)).SequenceEqual(MapChecks.Png), "Developer screenshot imported as local packaged resource");
            store.Save(409710, "bio-test", "Перенесённое руководство", ["BioShockQuest"], screenshots: [importedScreenshot]);
            string legacyBefore = File.ReadAllText(store.GetPath(409710));
            var portableSession = new EditorSession(); portableSession.Open(MapChecks.Project("bioshock-legacy"));
            portableSession.Change(p => AchievementGuideStore.ImportInto(p, store.GetPath(409710)));
            var migrated = portableSession.Project!.Document.AchievementGuides.Single();
            check(migrated is { Guide: "Перенесённое руководство", Title: "Название Steam", Screenshots.Count: 1 } &&
                portableSession.Project.GetAsset(migrated.Screenshots[0]).SequenceEqual(MapChecks.Png) && File.ReadAllText(store.GetPath(409710)) == legacyBefore,
                "Legacy guides migrate with local media without rewriting original developer work");
            bool wrongGame = false;
            try { var wrongSession = new EditorSession(); wrongSession.Open(MapChecks.Project()); wrongSession.Change(p => AchievementGuideStore.ImportInto(p, store.GetPath(409710))); }
            catch (InvalidDataException) { wrongGame = true; }
            check(wrongGame, "Legacy import rejects another game's guides");
            File.WriteAllText(store.GetPath(1546970), "invalid json", Encoding.UTF8);
            bool rejected = false;
            try { store.Save(1546970, "ach01", "must not overwrite"); }
            catch (System.Text.Json.JsonException) { rejected = true; }
            check(rejected && File.ReadAllText(store.GetPath(1546970)) == "invalid json", "DevTools does not overwrite corrupt existing file");
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                string imageDirectory = Path.Combine(directory, "images");
                if (Directory.Exists(imageDirectory))
                {
                    foreach (string file in Directory.GetFiles(imageDirectory)) File.Delete(file);
                    Directory.Delete(imageDirectory);
                }
                Directory.Delete(directory);
            }
        }
        var home = new DevToolsWindow(); home.Show(); Dispatcher.UIThread.RunJobs();
        check(home.GetVisualDescendants().OfType<Button>().Count() == 3, "DevTools home offers maps, achievements and BioShock diagnostics");
        home.Close();
        var session = new EditorSession(); var project = MapChecks.Project();
        project.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "ach01", Title = "Авторское достижение", Description = "Условие Steam", Guide = "Руководство из пакета",
            MissionIds = ["luigi-1"], Screenshots = ["assets/photo.png"], Icon = "assets/photo.png" });
        session.Open(project);
        int changed = 0;
        var editor = new AchievementEditorWindow(session, () => changed++, 1546970, "ACH01"); editor.Show(); Dispatcher.UIThread.RunJobs();
        check(editor.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem is not null, "Package achievement selected without profile or source tree");
        check(editor.GetVisualDescendants().OfType<ComboBox>().Count() == 1 && editor.GetVisualDescendants().OfType<NumericUpDown>().Single().Value == 20, "Package guide statistic picker and target");
        check(editor.GetVisualDescendants().OfType<TextBox>().Any(t => t.AcceptsReturn), "DevTools multiline achievement description editor");
        var text = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
        check(text.Text == "Руководство из пакета" && editor.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null), "Guide text and thumbnail loaded from gstmap assets");
        check(editor.GetVisualDescendants().OfType<Image>().Any(i => i.Width == 40 && i.Source is not null), "Achievement list displays packaged icon beside title");
        var save = editor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Сохранить достижение");
        check(!save.IsEnabled, "Selecting a guide does not mark it modified after deferred text events");
        text.Text = "Изменено в самостоятельном редакторе";
        Dispatcher.UIThread.RunJobs();
        save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        check(changed == 1 && session.IsDirty && session.Project!.Document.AchievementGuides.Single().Guide == text.Text,
            "Standalone guide editor uses shared package history without Desktop writes");
        session.Undo();
        check(session.Project!.Document.AchievementGuides.Single().Guide == "Руководство из пакета", "Undo restores guide edits and media");
        editor.Close(); Dispatcher.UIThread.RunJobs();
        session.Project!.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "ach02", Title = "Другое достижение" });
        using var offlineHttp = new HttpClient(new SteamCatalogChecks.Handler(_ => throw new HttpRequestException("offline")));
        var searchEditor = new AchievementEditorWindow(session, () => { }, 1546970, "ach01", http: offlineHttp);
        searchEditor.Show(); Dispatcher.UIThread.RunJobs();
        var search = searchEditor.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Поиск достижения по названию или ID");
        var list = searchEditor.GetVisualDescendants().OfType<ListBox>().Single();
        var guideText = searchEditor.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
        search.Text = "  ДРУГОЕ  "; Dispatcher.UIThread.RunJobs();
        check(list.ItemCount == 1 && list.Items[0]!.ToString()!.Contains("ach02"), "Achievement search matches title ignoring case and surrounding whitespace");
        search.Text = "ACH01"; Dispatcher.UIThread.RunJobs();
        check(list.ItemCount == 1 && list.SelectedItem is not null, "Achievement search matches ID ignoring case and restores selection");
        guideText.Text = "Черновик"; Dispatcher.UIThread.RunJobs();
        search.Text = "ach02"; Dispatcher.UIThread.RunJobs();
        check(list.ItemCount == 1 && guideText.Text == "Черновик", "Search continues during editing without losing the draft");
        searchEditor.Close(); Dispatcher.UIThread.RunJobs();
        check(searchEditor.IsVisible && searchEditor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("В достижении «Авторское достижение» есть несохранённые изменения") == true), "Close identifies genuinely modified achievement and offers save or reset");
        searchEditor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Сбросить достижение")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        check(guideText.Text == "Руководство из пакета", "Reset restores saved guide without deleting it");
        searchEditor.Close(); Dispatcher.UIThread.RunJobs();
        check(!searchEditor.IsVisible, "Unmodified achievement can close after reset and queued events");
        CheckSteamIcons(check);
        CheckBundledIcons(check);
        Console.WriteLine("PASS GST-DevTools: standalone package guides, thumbnails, undo, legacy import and consumer compatibility");
    }

    private static void CheckBundledIcons(Action<bool, string> check)
    {
        string path = Path.Combine("GameStatsTracker.Desktop", "BundledMaps", "bioshock-legacy-edition--bioshock-le.gstmap");
        if (!File.Exists(path)) return;
        var session = new EditorSession(); session.Open(GameStatsTracker.Maps.Core.MapPackage.Load(path));
        int localIcons = session.Project!.Document.AchievementGuides.Count(g => g.AppId == 409710 && g.Icon is not null);
        using var http = new HttpClient(new SteamCatalogChecks.Handler(_ => throw new HttpRequestException("offline")));
        var editor = new AchievementEditorWindow(session, () => { }, 409710, http: http,
            iconCacheDirectory: Path.Combine(AppContext.BaseDirectory, "unused-cache-" + Guid.NewGuid().ToString("N")));
        editor.Show(); Dispatcher.UIThread.RunJobs();
        var list = editor.GetVisualDescendants().OfType<ListBox>().Single();
        check(localIcons > 0 && list.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null),
            "Actual bundled BioShock map renders its packaged JPEG achievement icons in the list");
        check(!session.IsDirty, "Opening actual bundled map's achievement list leaves authored content unchanged");
        editor.Close(); Dispatcher.UIThread.RunJobs();
    }

    private static void CheckSteamIcons(Action<bool, string> check)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "editor-steam-icons-" + Guid.NewGuid().ToString("N"));
        var project = MapChecks.Project("bioshock-legacy");
        project.Document.AchievementGuides.AddRange([
            new() { AppId = 409710, Id = "local-icon", Title = "Local", Icon = "assets/photo.png" },
            new() { AppId = 409710, Id = "marker-icon", Title = "Marker icon" },
            new() { AppId = 409710, Id = "achievement_139", Title = "Авторское название", Description = "Авторское условие", Guide = "Сохранено", MissionIds = ["QuestId"] },
            new() { AppId = 409710, Id = "not-in-steam", Title = "Unknown" }
        ]);
        project.Document.Markers[0].Achievement = new(409710, "MARKER-ICON", "Marker icon");
        project.Document.Markers[0].Icon = "assets/photo.png";
        var handler = new SteamCatalogChecks.Handler(request => new(HttpStatusCode.OK) { Content = request.RequestUri!.Host == "steamcommunity.com"
            ? new StringContent(SteamCatalogChecks.Page(icon: "color.png")) : new ByteArrayContent(MapChecks.Png) });
        using var http = new HttpClient(handler);
        var session = new EditorSession(); session.Open(project);
        int changed = 0;
        var editor = new AchievementEditorWindow(session, () => changed++, 409710, "achievement_139", http, directory);
        try
        {
            editor.Show(); Dispatcher.UIThread.RunJobs();
            var text = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
            text.Text = "Несохранённый черновик";
            Pump(editor.LoadSteamIconsAsync());
            check(handler.Calls == 2, "Guide editor loads one public game page and only missing Steam images");
            check(editor.GetVisualDescendants().OfType<Image>().Count(i => i.Width == 40 && i.Source is not null) == 3,
                "Achievement list renders local, marker fallback and remote icons using case-insensitive API IDs");
            check(!session.IsDirty && changed == 0 && text.Text == "Несохранённый черновик" &&
                editor.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem!.ToString()!.Contains("achievement_139"),
                "Automatic Steam icon load preserves draft and selection without modifying the map");
            check(editor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Иконки: 3/4") == true),
                "Missing Steam icon has an explicit partial-load summary");
            var search = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Поиск достижения по названию или ID");
            search.Text = "ACHIEVEMENT_139"; Dispatcher.UIThread.RunJobs();
            check(editor.GetVisualDescendants().OfType<Image>().Count(i => i.Width == 40 && i.Source is not null) == 1 && handler.Calls == 2,
                "Filtering reuses remote bitmap without another download");
            editor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Включить иконки в .gstmap")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var guide = session.Project!.Document.AchievementGuides.Single(g => g.Id == "achievement_139");
            check(session.IsDirty && changed == 1 && guide.Icon is not null && session.Project.GetAsset(guide.Icon).SequenceEqual(MapChecks.Png),
                "Explicit icon import embeds downloaded bytes through shared undo history");
            check(guide is { Title: "Авторское название", Description: "Авторское условие", Guide: "Сохранено" } &&
                guide.MissionIds.SequenceEqual(new[] { "QuestId" }) && text.Text == "Несохранённый черновик",
                "Icon import never overwrites authored metadata, links or unsaved guide text");
            string package = Path.Combine(directory, "with-icons.gstmap");
            GameStatsTracker.Maps.Core.MapPackage.Save(package, session.Project);
            var loaded = GameStatsTracker.Maps.Core.MapPackage.Load(package);
            var savedGuide = loaded.Document.AchievementGuides.Single(g => g.Id == "achievement_139");
            check(loaded.GetAsset(savedGuide.Icon!).SequenceEqual(MapChecks.Png), "Steam icon is portable after gstmap save and reload");
            editor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Сбросить достижение")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs(); editor.Close(); Dispatcher.UIThread.RunJobs();
            check(!editor.IsVisible, "Viewing/importing icons does not block closing an unmodified guide");
            session.Undo();
            check(session.Project!.Document.AchievementGuides.Single(g => g.Id == "achievement_139").Icon is null && !session.IsDirty,
                "Undo removes explicit icon import without losing original authored data");

            var offlineHandler = new SteamCatalogChecks.Handler(_ => throw new HttpRequestException("offline"));
            using var offlineHttp = new HttpClient(offlineHandler);
            var offlineSession = new EditorSession(); offlineSession.Open(project);
            var offlineEditor = new AchievementEditorWindow(offlineSession, () => { }, 409710, "achievement_139", offlineHttp, directory);
            offlineEditor.Show(); Dispatcher.UIThread.RunJobs(); Pump(offlineEditor.LoadSteamIconsAsync());
            check(offlineHandler.Calls == 0 && offlineEditor.GetVisualDescendants().OfType<Image>().Count(i => i.Width == 40 && i.Source is not null) == 3,
                "New editor reuses account-free catalogue and image disk cache entirely offline");
            check(!offlineSession.IsDirty, "Offline icon display does not dirty project or require saving an achievement");
            offlineEditor.Close(); Dispatcher.UIThread.RunJobs();

            var errorEditor = new AchievementEditorWindow(offlineSession, () => { }, 409710, "achievement_139", offlineHttp, Path.Combine(directory, "empty-cache"));
            errorEditor.Show(); Dispatcher.UIThread.RunJobs(); Pump(errorEditor.LoadSteamIconsAsync());
            check(errorEditor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Не удалось загрузить иконки Steam") == true) &&
                errorEditor.GetVisualDescendants().OfType<Image>().Count(i => i.Width == 40 && i.Source is not null) == 2,
                "Offline first launch explains icon failure while retaining all local icons");
            errorEditor.Close(); Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            if (editor.IsVisible)
            {
                editor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Сбросить достижение")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                editor.Close(); Dispatcher.UIThread.RunJobs();
            }
            if (Directory.Exists(directory))
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)) File.Delete(file);
                foreach (string child in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories).OrderByDescending(p => p.Length)) Directory.Delete(child);
                Directory.Delete(directory);
            }
        }
    }

    private static void Pump(Task task)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(10))
        { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        if (!task.IsCompleted) throw new TimeoutException("Headless Steam icon load did not finish.");
        task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
}
