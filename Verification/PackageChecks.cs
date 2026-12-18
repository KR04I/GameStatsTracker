using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Packages;
using GameStatsTracker.Publishing;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.SDK;

internal static class PackageChecks
{
    public static void Run(Action<bool,string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "GST-" + Guid.NewGuid().ToString("N"));
        string feed = Path.Combine(root, "feed");
        using var key = RSA.Create(2048);
        using var http = new HttpClient();
        var store = new GameStore(Path.Combine(root,"user"), key.ExportSubjectPublicKeyInfoPem(), feed, http);
        try
        {
            var releases = new List<GameRelease>();
            foreach (string name in new[] { "Gta3De", "BioShock" })
            {
                var folder = Path.Combine(root,name);
                Directory.CreateDirectory(Path.Combine(folder,"runtime"));
                Directory.CreateDirectory(Path.Combine(folder,"BundledMaps"));
                foreach (var path in Directory.EnumerateFiles($"Modules/{name}/Project", "*", SearchOption.AllDirectories))
                    File.Copy(path, Path.Combine(folder,Path.GetRelativePath($"Modules/{name}/Project",path)));
                foreach (string dll in new[] { "GST." + name + ".dll", "GameStatsTracker.Games." + name + ".dll" })
                    File.Copy(Path.Combine(AppContext.BaseDirectory, dll),Path.Combine(folder,"runtime",dll));
                releases.Add(Publisher.Pack(Path.Combine(folder,"game.gstproj"),feed,key));
            }
            using (var another = RSA.Create(2048))
            {
                var foreign = new GameStore(store.Root, another.ExportSubjectPublicKeyInfoPem(), feed, http);
                bool denied = false;
                try { foreign.Install(Path.Combine(feed, releases[1].PackageName)); } catch (InvalidDataException) { denied = true; }
                check(denied && foreign.Installed(_ => {}).Count == 0, "Unknown signer rejected");
            }
            Task.Run(async () =>
            {
                var online = await store.RefreshAsync(default);
                foreach (var game in online.Games) await store.CoverAsync(game, default);
                await store.InstallAsync(online.Games[1],null,default);
            }).GetAwaiter().GetResult();
            check(store.Cached().Games.Length == 2 && store.Installed(_ => {}).Single().Project.GameId == "bioshock-legacy", "Selective installation from signed feed");
            var offline = new GameStore(store.Root, key.ExportSubjectPublicKeyInfoPem(), null, http);
            store.Install(Path.Combine(feed,releases[0].PackageName));
            using var model = new MainWindowViewModel(offline);
            var window = new MainWindow { DataContext = model };
            window.Show(); Dispatcher.UIThread.RunJobs();
            foreach (var release in releases.AsEnumerable().Reverse().Concat(releases))
            {
                var card = model.Games.Single(g => g.Id == release.GameId);
                check(card.ImageSource is not null && card.IsInstalled, "Installed cover");
                card.OpenCommand.Execute(null); Dispatcher.UIThread.RunJobs();
                check(model.GameContent is not null && TopLevel.GetTopLevel(model.GameContent) == window && model.IsGameDetailsPage,
                    "Embedded on-demand module: " + model.LogsText);
                check(model.Steam!.AppId == (release.GameId == "gta3-de" ? 1546970 : 409710), "Steam app from module");
                var browser = model.Browser!;
                var panel = (Expander)browser.Content!;
                panel.IsExpanded = true;
                Dispatcher.UIThread.RunJobs();
                var list = browser.GetVisualDescendants().OfType<ListBox>().Single();
                var edge = store.Read(release.GameId).Project.Relationships.First();
                list.SelectedItem = list.Items.Cast<object>().Single(i => i.ToString()!.EndsWith(" · " + edge.Source, StringComparison.Ordinal));
                Dispatcher.UIThread.RunJobs();
                var link = browser.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString()?.StartsWith(edge.Type + " →") == true);
                link.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                check(list.SelectedItem!.ToString()!.EndsWith(" · " + edge.Target, StringComparison.Ordinal), "Navigate to linked achievement");
                model.ShowGamesCommand.Execute(null); Dispatcher.UIThread.RunJobs();
                check(model.IsGamesPage && model.GameContent is null && !window.OwnedWindows.Any(), "Module closed on back");
            }
            window.Close();
            string testId = releases[0].GameId;
            Directory.CreateDirectory(store.UserDirectory(testId));
            string personal = Path.Combine(store.UserDirectory(testId), "test.txt");
            File.WriteAllText(personal, "ok");
            store.Remove(testId);
            check(File.Exists(personal) && store.Installed(_ => {}).Count == 1, "Removal keeps user data and other modules");
            var archive = Path.Combine(feed,releases[0].PackageName);
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
            {
                zip.GetEntry("cover.jpg")!.Delete();
                using var entry = zip.CreateEntry("cover.jpg").Open(); entry.WriteByte(1);
            }
            bool rejected = false;
            try { store.Install(archive); } catch (InvalidDataException) { rejected = true; }
            check(rejected && store.Installed(_ => {}).Count == 1, "Modified content rejected before activation");
            var manual = new GameProject("manual", "Test", "", "1.0.0", null,
                new("manual", 1, [new("coin", "1", "Coin") { TrackingMode = "manual" }]))
                { Completion = [new("Total", [new("Coins","coin")])] };
            var dir = Directory.CreateDirectory(Path.Combine(root,"manual")).FullName;
            string source = Path.Combine(dir,"test.gstproj");
            void Pack(GameProject p)
            {
                File.WriteAllText(source,JsonSerializer.Serialize(p,GameProject.Json));
                store.Install(Path.Combine(feed,Publisher.Pack(source,feed,key).PackageName));
            }
            Pack(manual);
            using var checklist = new MainWindowViewModel(offline);
            var host = new MainWindow { DataContext = checklist };
            host.Show(); Dispatcher.UIThread.RunJobs();
            checklist.Games.Single(g => g.Id == manual.GameId).OpenCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            check(checklist.Completion.Contains("0/1"), "Manual progress starts empty: " + checklist.LogsText);
            var box = checklist.GameContent!.GetVisualDescendants().OfType<CheckBox>().Single();
            box.IsChecked = true;
            box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            check(checklist.Completion.Contains("1/1"), "Manual progress applied");
            checklist.ShowGamesCommand.Execute(null);
            Pack(manual with { Version = "1.1.0" });
            checklist.Games.Single(g => g.Id == manual.GameId).OpenCommand.Execute(null);
            check(store.Read("manual").Project.Version == "1.1.0" && checklist.Completion.Contains("1/1"), "Updated content retains user state");
            checklist.ShowGamesCommand.Execute(null);
            var brokenRuntime = Directory.CreateDirectory(Path.Combine(dir, "runtime")).FullName;
            File.Copy(Path.Combine(AppContext.BaseDirectory, "GST.Gta3De.dll"), Path.Combine(brokenRuntime, "GST.Gta3De.dll"));
            Pack(manual with { Version = "1.2.0", Runtime = new("GST.Gta3De.dll", "Missing.EntryPoint") });
            checklist.Games.Single(g => g.Id == manual.GameId).OpenCommand.Execute(null);
            check(checklist.IsGamesPage && store.Read("manual").Project.Version == "1.1.0", "Failed activation restores last working version");
            checklist.Games.Single(g => g.Id == manual.GameId).OpenCommand.Execute(null);
            check(checklist.IsGameDetailsPage && checklist.Completion.Contains("1/1"), "Restored version still usable");
            host.Close();
            var metric = new GameProject("test", "Test", "", "1.0.0", null, new("test", 1,
                [new("statistic", "score", "Score"), new("mission", "a", "A"), new("mission", "b", "B")]))
            {
                Relationships = [new("mission:a", "related-to", "mission:b")],
                Completion = [new("challenge", [new("Points", "statistic", Target: 20), new("Either", "mission", 1, ["a","b"])])]
            };
            metric.Validate();
            var state = GameStatsTracker.Core.Statistics.GameStateSnapshot.Create("test", "session", "test",
                GameStatsTracker.Core.Statistics.StatisticsAvailability.Ready, "",
                [KeyValuePair.Create(new GameStatsTracker.Core.Statistics.GameObjectKey("mission", "a"), GameStatsTracker.Core.Statistics.GameObjectStatus.Completed)])
                with { Statistics = new Dictionary<string,decimal?> { ["score"] = 20 } };
            check(metric.Related("mission:b").Single() == "mission:a" && metric.Evaluate(metric.Completion[0], state).All(g => g.Completed == 1), "Reverse links, numeric and alternative rules");
            check(metric.Evaluate(metric.Completion[0], state with { CatalogVersion = 2 }).All(g => g.Completed == 0 && g.Unknown > 0), "Wrong catalog never confirms progress");
            var achievement = new GameStatsTracker.Core.Statistics.GameObjectDefinition("achievement", "ACH", "Achievement");
            var fakeSave = state with { Objects = new Dictionary<GameStatsTracker.Core.Statistics.GameObjectKey, GameStatsTracker.Core.Statistics.GameObjectStatus>
                { [new("achievement", "ACH")] = GameStatsTracker.Core.Statistics.GameObjectStatus.Completed } };
            check(metric.Resolve(achievement, fakeSave) == GameStatsTracker.Core.Statistics.GameObjectStatus.Unknown &&
                metric.Resolve(achievement, null, new Dictionary<string, bool?> { ["ACH"] = true }) == GameStatsTracker.Core.Statistics.GameObjectStatus.Completed,
                "Steam, not the save, determines achievement completion");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
