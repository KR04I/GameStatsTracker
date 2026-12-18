using System.Text;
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
        var editor = new AchievementEditorWindow(); editor.Show(); Dispatcher.UIThread.RunJobs();
        check(editor.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex == 0, "DevTools game selection initialized");
        check(editor.GetVisualDescendants().OfType<ComboBox>().Count() == 2 && editor.GetVisualDescendants().OfType<NumericUpDown>().Single().Value == 20, "DevTools statistic picker and editable target");
        check(editor.GetVisualDescendants().OfType<TextBox>().Any(t => t.AcceptsReturn), "DevTools multiline achievement description editor");
        editor.Close(); Dispatcher.UIThread.RunJobs();
        Console.WriteLine("PASS DevTools: home, game selection, JSON save/update and consumer compatibility");
    }
}
