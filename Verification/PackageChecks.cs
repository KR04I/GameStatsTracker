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
using GameStatsTracker.Maps.Core;

internal static class PackageChecks
{
    public static void Run(Action<bool,string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "GST-" + Guid.NewGuid().ToString("N"));
        string feed = Path.Combine(root, "feed");
        using var key = RSA.Create(2048);
        using var http = new HttpClient();
        var store = GameStore.ForDistribution(Path.Combine(root,"user"), key.ExportSubjectPublicKeyInfoPem(), feed, http, PackageChannel.Development);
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
            Task.Run(() => ReleaseChecks.Run(root, feed, key, check)).GetAwaiter().GetResult();
            CheckChannelIsolation(root, http, check);
            var sample = new ReleaseEntry("Demo", "demo", "Demo", "", "inDevelopment");
            foreach (var mode in Enum.GetValues<PackageChannel>())
            {
                check(sample.AvailableIn(mode) == (mode == PackageChannel.Development) &&
                      (sample with { Status = "testing" }).AvailableIn(mode) == (mode != PackageChannel.Stable) &&
                      (sample with { Status = "released" }).AvailableIn(mode), $"{mode}: game status matrix");
            }
            foreach (var channel in new[] { PackageChannel.ClosedBeta, PackageChannel.Stable })
                CheckDistribution(root, channel, feed, key, http, releases, check);
            var offline = new GameStore(store.Root, key.ExportSubjectPublicKeyInfoPem(), null, http);
            store.Install(Path.Combine(feed,releases[0].PackageName));
            using var model = new MainWindowViewModel(offline);
            var window = new MainWindow { DataContext = model };
            window.Show(); Dispatcher.UIThread.RunJobs();
            var updateButton = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == model.UpdateDesktopCommand);
            check(!updateButton.IsEffectivelyVisible, "A current Desktop does not show an update button");
            model.DesktopUpdate = new("Stable", "0.1.1", 10, new string('A', 64));
            Dispatcher.UIThread.RunJobs();
            check(updateButton.IsEffectivelyVisible && updateButton.Content?.ToString() == "Обновить приложение",
                "Available application update has its own visible action");
            if (GameStatsTracker.Desktop.AppInfo.ShowPublicVersion)
            {
                var current = GameStatsTracker.Desktop.AppInfo.ReleaseVersion;
                model.DesktopUpdate = model.DesktopUpdate with { Version = current, Revision = 2 };
                check(model.UpdateTitle == $"Доступно обновление для v{current}", "Same-version prompt hides internal revision");
            }
            model.DesktopUpdate = null;
            foreach (var release in releases.AsEnumerable().Reverse().Concat(releases))
            {
                var card = model.Games.Single(g => g.Id == release.GameId);
                check(card.ImageSource is not null && card.IsInstalled, "Installed cover");
                card.OpenCommand.Execute(null);
                PumpUntil(() => !model.IsBusy);
                check(model.GameFolders is not null, "Signed game module supplies the installation profile: " + model.LogsText);
                var folders = model.GameFolders!;
                var folderPanel = window.GetVisualDescendants().OfType<Expander>().Single(e => e.DataContext == folders);
                check(folderPanel.IsVisible && folderPanel.IsExpanded == (folders.Installation is null || folders.Saves is null),
                    "Show the folder picker automatically for unresolved game data");
                if (release.GameId == "gta3-de" && !File.Exists(Path.Combine(store.UserDirectory(release.GameId), "game-folders.json")))
                {
                    folderPanel.IsExpanded = true;
                    Dispatcher.UIThread.RunJobs();
                    var fields = folderPanel.GetVisualDescendants().OfType<TextBox>().ToArray();
                    check(fields.Length == 2 && fields[0].Text == folders.Installation && fields[1].Text == folders.Saves,
                        "Folder editor prefills both paths");
                    fields[0].Text = root;
                    Dispatcher.UIThread.RunJobs();
                    var apply = folderPanel.GetVisualDescendants().OfType<Button>().Single(b => b.Command == folders.ApplyCommand);
                    apply.Command!.Execute(null);
                    PumpUntil(() => !folders.ApplyCommand.IsRunning);
                    check(folders.Error?.Contains("LibertyCity.exe") == true && ReferenceEquals(folders, model.GameFolders),
                        "Invalid installation leaves the current page open and explains the missing game file");
                    var custom = Directory.CreateDirectory(Path.Combine(root, "custom saves")).FullName;
                    File.Copy("samples/E_other_money.sav", Path.Combine(custom, "GTA3sf1.sav"));
                    fields[0].Text = "";
                    fields[1].Text = custom;
                    Dispatcher.UIThread.RunJobs();
                    apply.Command.Execute(null);
                    PumpUntil(() => !folders.ApplyCommand.IsRunning && !model.IsBusy);
                    check(model.GameFolders?.Saves == custom && model.IsGameDetailsPage,
                        "Applying a valid custom save folder reopens the tracker with the new data source");
                    PumpUntil(() => model.LogsText.Contains("GTA3sf1.sav", StringComparison.OrdinalIgnoreCase) && model.LogsText.Contains(custom));
                }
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
            CheckDelivery(root, feed, key, store, personal, check);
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

    private static void PumpUntil(Func<bool> done)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (timeout.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("Game folder lookup timed out.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void CheckChannelIsolation(string root, HttpClient http, Action<bool, string> check)
    {
        var profile = Path.Combine(root, "shared-profile");
        var source = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "channel-project")).FullName, "game.gstproj");
        var project = new GameProject("sample", "Sample", "", "1.0.0", null,
            new("sample", 1, [new("item", "one", "One") { TrackingMode = "manual" }]));
        GameStore Create(PackageChannel channel, string version)
        {
            using var key = RSA.Create(2048);
            string feed = Path.Combine(root, "feeds", channel.ToString());
            File.WriteAllText(source, JsonSerializer.Serialize(project with { Version = version }, GameProject.Json));
            Publisher.Pack(source, feed, key);
            string pem = key.ExportSubjectPublicKeyInfoPem();
            return GameStore.ForDistribution(profile, pem, feed, http, channel);
        }
        var dev = Create(PackageChannel.Development, "1.0.9");
        var beta = Create(PackageChannel.ClosedBeta, "1.0.0");
        var stable = Create(PackageChannel.Stable, "1.0.0");
        Directory.CreateDirectory(dev.UserDirectory(project.GameId));
        File.WriteAllText(Path.Combine(dev.UserDirectory(project.GameId), "manual.json"), "[]");
        Task.Run(async () =>
        {
            foreach (var target in new[] { dev, beta, stable })
            {
                if (target.Cached().Games.Length != 0) throw new Exception("Another channel leaked its catalog");
                var catalog = await target.RefreshAsync(default);
                await target.InstallAsync(catalog.Games.Single(), null, default);
            }
        }).GetAwaiter().GetResult();
        check(dev.Read(project.GameId, true).Project.Version == "1.0.9" && beta.Read(project.GameId, true).Project.Version == "1.0.0" &&
              stable.Read(project.GameId, true).Project.Version == "1.0.0" && dev.Cached().Games.Single().Version == "1.0.9" &&
              beta.Cached().Games.Single().Version == "1.0.0", "A newer dev preview does not block signed beta and stable installs");
        beta.Remove(project.GameId);
        check(stable.Installed(_ => {}).Count == 1 && dev.Installed(_ => {}).Count == 1 &&
              File.ReadAllText(Path.Combine(beta.UserDirectory(project.GameId), "manual.json")) == "[]",
              "Removing a beta tracker keeps developer and stable installations and shared progress");
    }

    private static void CheckDistribution(string root, PackageChannel channel, string feed, RSA key, HttpClient http,
        List<GameRelease> releases, Action<bool, string> check)
    {
        string pem = key.ExportSubjectPublicKeyInfoPem();
        var user = GameStore.ForDistribution(Path.Combine(root, "existing"), pem, feed, http, channel);
        var fresh = GameStore.ForDistribution(Path.Combine(root, "fresh"), pem, null, http, channel);
        // Simulate a previously available game that was withdrawn from this channel.
        var preview = new GameStore(user.Root, pem, feed, http);
        Task.Run(() => preview.RefreshAsync(default)).GetAwaiter().GetResult();
        foreach (var release in releases) preview.Install(Path.Combine(feed, release.PackageName));
        check(user.InDevelopment.Keys.ToHashSet().SetEquals(ReleaseEntry.Load().Where(e => !e.AvailableIn(channel)).Select(e => e.GameId)),
            $"{channel} enforces the embedded release list");
        using var model = new MainWindowViewModel(user);
        foreach (var release in releases)
        {
            var card = model.Games.Single(g => g.Id == release.GameId);
            var local = Path.Combine(feed, release.PackageName);
            if (!user.InDevelopment.ContainsKey(release.GameId))
            {
                fresh.Install(local);
                check(!card.IsInDevelopment && card.OpenCommand.CanExecute(null) && fresh.Read(card.Id).Project.GameId == card.Id,
                    "Released tracker remains installable offline");
                continue;
            }

            check(card.IsInDevelopment && !card.IsInstalled && card.ImageSource is null && !card.HasUpdate &&
                !card.OpenCommand.CanExecute(null) && !card.InstallCommand.CanExecute(null) && !card.RemoveCommand.CanExecute(null),
                "Cached catalog and installed previews cannot activate an announcement");
            check(user.Cached().Games.All(g => g.GameId != card.Id) && user.Installed(_ => {}).All(g => g.Project.GameId != card.Id),
                "Preview metadata excluded from release lists");
            bool Denied(Action action)
            {
                try { action(); return false; }
                catch (InvalidOperationException e) when (e.Message.Contains("в разработке")) { return true; }
            }
            check(Denied(() => fresh.Install(local)) && !Directory.Exists(Path.Combine(fresh.Root, "Games", card.Id)),
                "Valid signed preview rejected before extraction");
            check(Denied(() => user.Read(card.Id)) && Denied(() => fresh.InstallAsync(release, null, default).GetAwaiter().GetResult()) &&
                Denied(() => fresh.CoverAsync(release, default).GetAwaiter().GetResult()),
                "Distribution rejects preview activation, download and cover requests before accessing a feed");
        }
    }

    private static void CheckDelivery(string root, string feed, RSA key, GameStore store, string personal, Action<bool,string> check)
    {
        var module = Path.Combine(root, "sources", "Gta3De");
        var bin = Directory.CreateDirectory(Path.Combine(module, "bin", "Release", "net10.0")).FullName;
        foreach (var name in new[] { "GST.Gta3De.dll", "GameStatsTracker.Games.Gta3De.dll" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(bin, name));
        var folder = Directory.CreateDirectory(Path.Combine(module, "Project")).FullName;
        var file = Path.Combine(folder, "game.gstproj");
        File.Copy("Modules/Gta3De/Project/game.gstproj", file);
        var before = GameProject.Read(file);
        var map = MapChecks.Project(before.GameId);
        map.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "ach03", Title = "Тест", Guide = "Описание из редактора",
            Screenshots = ["assets/photo.png"], Statistic = new("taxi", 100), MissionIds = ["luigi-1"], Tags = ["grind", "online"] });
        var bundled = Path.Combine(folder, "BundledMaps");
        var saved = new BundledMapCatalog(bundled).Publish(map);
        check(Path.GetDirectoryName(saved.Path) == bundled && !Directory.Exists(Path.Combine(bundled, "BundledMaps")), "No nested BundledMaps on export");
        var index = Path.Combine(feed, "catalog.json");
        var hash = PackageManifest.Hash(index);
        var original = File.ReadAllBytes(file);
        var first = TrackerDelivery.Deliver(file, feed, key, false, store);
        var second = TrackerDelivery.Deliver(file, feed, key, false, store);
        var installed = store.Read(before.GameId, checkFiles: true);
        check(Version.Parse(second.Version) > Version.Parse(first.Version) && installed.Project.Version == second.Version &&
            File.ReadAllBytes(file).SequenceEqual(original) && PackageManifest.Hash(index) == hash && !File.Exists(Path.Combine(feed, first.PackageName)),
            "Repeated local application installs signed previews without publishing or changing source version");
        using (var steam = new SteamViewModel(storageDirectory: store.Root, appId: 1546970, gameDirectory: installed.Directory, gameId: before.GameId))
        {
            steam.ApplyStatistics("test", new Dictionary<string,decimal?> { ["taxi"] = 30 });
            var row = steam.GetAchievement("ACH03");
            check(row.Tags is ["grind", "online"], "Installed local package carries authored tags through to the achievement card");
            check(row.Guide == "Описание из редактора" && row.ScreenshotAssets.Single().SequenceEqual(MapChecks.Png) &&
                row.HasStatisticProgress && row.StatisticProgress.StartsWith("30/100") && steam.GetMissionAchievements("luigi-1").Count == 1,
                "Desktop reads the preview's description, screenshot, mission and statistic by Steam ID");
        }
        var nested = Directory.CreateDirectory(Path.Combine(bundled, "BundledMaps"));
        bool failed = false;
        try { TrackerDelivery.Deliver(file, feed, key, true, store); } catch (InvalidDataException) { failed = true; }
        check(failed && PackageManifest.Hash(index) == hash && File.ReadAllBytes(file).SequenceEqual(original), "Bad publication preserves catalog and project");
        nested.Delete();
        var released = TrackerDelivery.Deliver(file, feed, key, true, store);
        var catalog = SignedDocument.Verify<DistributionCatalog>(File.ReadAllBytes(index), key.ExportSubjectPublicKeyInfoPem());
        check(Version.Parse(released.Version) > Version.Parse(second.Version) && GameProject.Read(file).Version == released.Version &&
            catalog.Games.Length == 2 && catalog.Games.Contains(released) && store.Read(before.GameId).Project.Version == second.Version,
            "Publication exceeds local preview, keeps second game and only updates signed catalog and project");
        store.Install(Path.Combine(feed, released.PackageName), expected: released);
        check(store.Read(before.GameId, true).Project.Version == released.Version && File.ReadAllText(personal) == "ok", "Update after previews keeps personal progress");
    }
}
