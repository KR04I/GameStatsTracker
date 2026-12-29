using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Games.Gta3De.Services;
#if GST_INTEGRATION
using GameStatsTracker.DevTools;
#endif
using GameStatsTracker.Maps.Core;

internal static class MapChecks
{
    // Original generated test asset (1×1); no authored game map or third-party mapping data.
    internal static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0y4AAAAASUVORK5CYII=");
    internal static MapProject Project(string game = "gta3-de", string map = "test-city") => new(
        new MapDocument { GameId = game, MapId = map, BaseImage = "assets/base.png", Title = "Собственная тестовая карта",
            Categories = [new() { Id = "packages", Title = "Пакеты", Symbol = "◆" }, new() { Id = "notes", Title = "Заметки" }],
            Markers = [new() { Id = "stable-30", Title = "Пакет №30", Description = "Описание\nВторая строка", CategoryId = "packages", U = 0.3, V = 0.7,
                Binding = new("hidden-package", "30"), Screenshots = ["assets/photo.png"] },
                new() { Id = "info", Title = "Справка", CategoryId = "notes", U = 0.1, V = 0.2 }] },
        new() { ["assets/base.png"] = Png, ["assets/photo.png"] = Png });

    internal static GameStateSnapshot Snapshot(string game = "gta3-de", string session = "session-a", bool completed = false) =>
        GameStateSnapshot.Create(game, session, "synthetic", StatisticsAvailability.Ready, "test",
            [KeyValuePair.Create(new GameObjectKey("hidden-package", "30"), completed ? GameObjectStatus.Completed : GameObjectStatus.Available)]);

    public static void Run(Action<bool, string> check)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "map-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var files = new List<string>();
        void Reject(Action action, string message)
        {
            bool rejected = false;
            try { action(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, message);
        }
        string FilePath(string name) { string p = Path.Combine(directory, name); files.Add(p); return p; }
        try
        {
            var project = Project();
            var schema = GameStatsTracker.Core.Steam.SteamAchievementCatalog.Parse(Encoding.UTF8.GetBytes("""
                {"game":{"availableGameStats":{"achievements":[
                {"name":"ACH_TEST","displayName":"Тест","description":"Описание","icon":"https://cdn.akamai.steamstatic.com/icon.jpg","icongray":"gray.jpg"}]}}}
                """));
            check(schema.Count == 1 && schema[0].Id == "ACH_TEST" && schema[0].Title == "Тест" &&
                schema[0].IconUrl.EndsWith("icon.jpg") && schema[0].IsUnlocked is null && schema[0].UnlockedAt is null,
                "App schema must preserve achievement IDs/icons without player progress");
            MapValidation.Validate(project);
            var marker = project.Document.Markers[0];
            var achievementProject = Project();
            var achievementMarker = achievementProject.Document.Markers[0];
            achievementMarker.Achievement = new(1546970, "TEST", "Тестовое достижение");
            achievementMarker.Icon = "assets/icon.png";
            achievementProject.AddAsset("assets/icon.png", Png);
            var achievements = new Dictionary<(int AppId, string Id), bool?> { [(1546970, "TEST")] = true };
            check(MarkerState.Resolve(achievementProject.Document, achievementMarker, null, achievements) == GameObjectStatus.Completed,
                "Steam achievement should complete marker without game snapshot");
            achievements[(1546970, "TEST")] = false;
            check(MarkerState.Resolve(achievementProject.Document, achievementMarker, Snapshot(completed: true), achievements) == GameObjectStatus.Available,
                "Save progress must not override locked Steam achievement");
            check(MarkerState.Resolve(achievementProject.Document, achievementMarker, Snapshot(completed: true)) == GameObjectStatus.Unknown,
                "Missing Steam progress must stay unknown");
            achievements.Clear(); achievements[(409710, "TEST")] = true;
            check(MarkerState.Resolve(achievementProject.Document, achievementMarker, null, achievements) == GameObjectStatus.Unknown,
                "Steam app IDs must isolate achievement states");
            string achievementPackage = FilePath("achievement.gstmap");
            MapPackage.Save(achievementPackage, achievementProject);
            var achievementLoaded = MapPackage.Load(achievementPackage);
            check(achievementLoaded.Document.Markers[0].Achievement == achievementMarker.Achievement &&
                achievementLoaded.Document.Markers[0].Icon == "assets/icon.png" && achievementLoaded.Assets.ContainsKey("assets/icon.png"),
                "Achievement and marker icon must survive package roundtrip");
            var invalidIcon = achievementProject.Clone(); invalidIcon.Document.Markers[0].Icon = "https://example.com/icon.png";
            Reject(() => MapValidation.Validate(invalidIcon), "Remote marker icon accepted");
            achievementProject.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "TEST", Title = "Каталог Steam", Description = "Условие",
                Guide = "Авторское руководство", Icon = "assets/icon.png", Screenshots = ["assets/photo.png"], MissionIds = ["luigi-1"], Statistic = new("jumps", 20) });
            achievementProject.AddAsset("assets/guide-only.png", Png);
            achievementProject.Document.AchievementGuides[0].Screenshots = ["assets/guide-only.png"];
            achievementProject.Document.AchievementGuides[0].Tags = ["grind", "collectible"];
            MapPackage.Save(achievementPackage, achievementProject);
            var guidePackage = MapPackage.Load(achievementPackage);
            check(guidePackage.Document.AchievementGuides[0].Tags is ["grind", "collectible"], "Tag IDs survive a gstmap roundtrip");
            var invalidTags = achievementProject.Clone();
            invalidTags.Document.AchievementGuides[0].Tags = ["grind", "grind"];
            Reject(() => MapValidation.Validate(invalidTags), "Duplicate achievement tag accepted");
            invalidTags.Document.AchievementGuides[0].Tags = ["made_up"];
            Reject(() => MapValidation.Validate(invalidTags), "Unknown achievement tag accepted");
            check(guidePackage.Document.AchievementGuides.Single() is { Guide: "Авторское руководство", Description: "Условие", Statistic.Target: 20 } &&
                guidePackage.Document.AchievementGuides[0].MissionIds.SequenceEqual(["luigi-1"]) && guidePackage.GetAsset("assets/guide-only.png").SequenceEqual(Png),
                "Standalone gstmap contains guide text, quest links, statistic and guide-only images");
            var duplicateGuide = achievementProject.Clone();
            duplicateGuide.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "test", Title = "duplicate" });
            Reject(() => MapValidation.Validate(duplicateGuide), "Case-insensitive duplicate guide accepted");
            var unsafeGuide = achievementProject.Clone(); unsafeGuide.Document.AchievementGuides[0].Screenshots = ["assets/../escape.png"];
            Reject(() => MapValidation.Validate(unsafeGuide), "Unsafe package guide image path accepted");
            var missingGuide = achievementProject.Clone(); missingGuide.Document.AchievementGuides[0].Icon = "assets/missing.png";
            Reject(() => MapValidation.Validate(missingGuide), "Missing package guide icon accepted");
            var invalidStatistic = achievementProject.Clone(); invalidStatistic.Document.AchievementGuides[0].Statistic = new("jumps", 0);
            Reject(() => MapValidation.Validate(invalidStatistic), "Invalid package guide target accepted");
            var key = new GameObjectKey("hidden-package", "30");
            var store = new GameObjectStateStore();
            int updates = 0; store.Changed += _ => updates++;
            store.Publish(Snapshot());
            check(MarkerState.Resolve(project.Document, marker, store.Get("gta3-de")) == GameObjectStatus.Available, "Initial marker state");
            store.Publish(Snapshot(completed: true));
            check(updates == 2 && MarkerState.Resolve(project.Document, marker, store.Get("gta3-de")) == GameObjectStatus.Completed, "Package 30 did not update its bound marker");
            check(MarkerState.Resolve(project.Document, project.Document.Markers[1], store.Get("gta3-de")) == GameObjectStatus.Unknown, "Informational marker acquired progress");
            store.Publish(Snapshot("second-game", completed: false));
            check(store.Get("gta3-de")!.Objects[key] == GameObjectStatus.Completed && store.Get("second-game")!.Objects[key] == GameObjectStatus.Available, "Games mixed progress");
            check(MarkerState.Resolve(project.Document, marker, store.Get("second-game")) == GameObjectStatus.Unknown, "Wrong-game snapshot accepted");
            check(MarkerState.Resolve(project.Document, marker, Snapshot() with { CatalogVersion = 2 }) == GameObjectStatus.Unknown, "Wrong catalog version accepted");
            check(MarkerState.Resolve(project.Document, marker, Snapshot() with { Availability = StatisticsAvailability.Loading }) == GameObjectStatus.Unknown, "Loading treated as available");
            check(MarkerState.Resolve(project.Document, marker, Snapshot() with { Objects = new Dictionary<GameObjectKey, GameObjectStatus>() }) == GameObjectStatus.Unknown, "Missing object treated as uncollected");
            store.Publish(Snapshot(session: "older-save"));
            check(store.Get("gta3-de")!.Objects[key] == GameObjectStatus.Available, "Session progress was unioned instead of replaced");
            var mutable = new Dictionary<GameObjectKey, GameObjectStatus> { [key] = GameObjectStatus.Completed };
            store.Publish(Snapshot() with { Objects = mutable }); mutable.Clear();
            check(store.Get("gta3-de")!.Objects.Count == 1, "Store did not own snapshot data");

            var viewport = new MapViewport { Width = 900, Height = 600, ImageWidth = 2000, ImageHeight = 1000 };
            var point = viewport.ToScreen(marker.U, marker.V);
            var uv = viewport.FromScreen(point.X, point.Y);
            check(Math.Abs(uv.U - marker.U) < 1e-10 && Math.Abs(uv.V - marker.V) < 1e-10, "Map placement inverse");
            var anchor = viewport.FromScreen(250, 140); viewport.ZoomAt(250, 140, 2);
            var after = viewport.FromScreen(250, 140);
            check(Math.Abs(anchor.U - after.U) < 1e-10 && Math.Abs(anchor.V - after.V) < 1e-10, "Zoom anchor moved");

            string package = FilePath("roundtrip.gstmap");
            project.AddAsset("assets/unused.png", Png); MapPackage.Save(package, project);
            var loaded = MapPackage.Load(package);
            check(loaded.Document.Markers[0].Id == marker.Id && loaded.Document.Markers[0].Binding == marker.Binding &&
                loaded.Document.Markers[0].Description == marker.Description && loaded.Document.Markers[0].U == marker.U &&
                loaded.Document.Markers[0].Screenshots.SequenceEqual(marker.Screenshots), "Package roundtrip lost authored data");
            check(loaded.Assets.Count == 2 && loaded.GetAsset("assets/base.png").SequenceEqual(Png), "Export resources incorrect");
            using (var zip = ZipFile.OpenRead(package))
            {
                check(zip.Entries.Count == 3 && zip.Entries.All(e => e.FullName == "map.json" || e.FullName.StartsWith("assets/")), "Export contained extra data");
                using var reader = new StreamReader(zip.GetEntry("map.json")!.Open());
                string json = reader.ReadToEnd();
                check(!json.Contains("isCollected") && !json.Contains("hiddenMarkers") && !json.Contains("sessionId"), "User state leaked into content");
            }
            foreach (Action<MapProject> corrupt in new Action<MapProject>[] {
                p => p.Document.SchemaVersion = 99, p => p.Document.GameId = "../escape", p => p.Document.MapId = "C:\\bad",
                p => p.Document.Markers[0].U = double.NaN, p => p.Document.Markers[0].V = 1.1,
                p => p.Document.Markers[0].CategoryId = "absent", p => p.Document.Markers[1].Id = marker.Id,
                p => p.Document.Markers[1].Binding = marker.Binding, p => p.Document.Markers[1].Binding = new("hidden-package", "30", 2),
                p => p.Document.Categories[0].Color = "evil", p => p.Document.BaseImage = "https://server/image.png",
                p => p.Document.Markers[0].Screenshots.Add("assets/../escape.png"), p => p.AddAsset("assets/base.png", new byte[30]),
                p => p.Document.Categories = null!, p => p.Document.Markers = null!, p => p.Document.Markers[0] = null!,
                p => p.Document.Markers[0].Binding = new(null!, "30"), p => p.Document.Markers[0].Screenshots = null! })
            {
                var invalid = Project(); corrupt(invalid);
                Reject(() => MapValidation.Validate(invalid), "Invalid map content accepted");
            }
            foreach (string path in new[] { "assets/../bad.png", "assets\\bad.png", "../bad.png", "assets/a.svg", "assets//a.png", "/assets/a.png" })
                check(!MapValidation.IsAssetPath(path), "Unsafe asset path accepted: " + path);
            string evil = FilePath("malformed.gstmap");
            void Archive(params (string Name, byte[] Bytes)[] entries)
            {
                using var zip = new ZipArchive(new FileStream(evil, FileMode.Create), ZipArchiveMode.Create);
                foreach (var e in entries) { using var output = zip.CreateEntry(e.Name).Open(); output.Write(e.Bytes); }
            }
            byte[] validJson = JsonSerializer.SerializeToUtf8Bytes(Project().Document, MapJson.Options);
            foreach (string bad in new[] { "../outside.png", "assets\\outside.png", "https://server/a.png", "assets/script.js" })
            {
                Archive(("map.json", validJson), (bad, Png)); Reject(() => MapPackage.Load(evil), "Unsafe zip entry accepted");
            }
            Archive(("map.json", validJson), ("map.json", validJson)); Reject(() => MapPackage.Load(evil), "Duplicate archive entry accepted");
            Archive(("map.json", Encoding.UTF8.GetBytes("null")), ("assets/base.png", Png)); Reject(() => MapPackage.Load(evil), "Null document accepted");
            Archive(("map.json", Encoding.UTF8.GetBytes("{bad")), ("assets/base.png", Png)); Reject(() => MapPackage.Load(evil), "Malformed JSON accepted");
            byte[] huge = (byte[])Png.Clone(); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(16), 100000);
            Reject(() => ImageAsset.Validate(huge), "Oversized image header accepted");

            var catalog = Gta3DeObjectCatalog.Create();
            check(catalog.Objects.Count(o => o.Kind == "hidden-package") == 100 && catalog.Objects[29].ObjectId == "30", "Adapter catalog unstable");
            check(MapValidation.CheckCatalog(project.Document, catalog, false).Count == 0, "Valid partial map rejected");
            check(MapValidation.CheckCatalog(project.Document, catalog, true).Count == catalog.Objects.Count(o => o.Members is null) - 1,
                "Incomplete map passed completeness check");
            var unknown = Project(); unknown.Document.Markers[0].Binding = new("hidden-package", "101");
            check(MapValidation.CheckCatalog(unknown.Document, catalog, false).Count == 1, "Unknown object passed catalog check");

            string prefsDir = Path.Combine(directory, "preferences");
            var preferences = new MapPreferenceRepository(prefsDir);
            preferences.Save("alice", "gta3-de", "test-city", new() { HiddenMarkers = [marker.Id], HideCompleted = true, Zoom = 2 });
            check(preferences.Load("alice", "gta3-de", "test-city").HiddenMarkers.Contains(marker.Id), "Preferences not persisted");
            check(!preferences.Load("bob", "gta3-de", "test-city").HideCompleted && !preferences.Load("alice", "other", "test-city").HideCompleted &&
                !preferences.Load("alice", "gta3-de", "other-map").HideCompleted, "Preferences not scoped by user/game/map");

#if GST_INTEGRATION
            var session = new EditorSession(); session.Open(Project());
            check(!session.IsDirty, "Opened editor draft dirty");
            session.Change(p => p.Document.Markers[0].U = 0.8);
            check(session.IsDirty && session.Project!.Document.Markers[0].Id == marker.Id && session.CanUndo, "Editor changed marker identity");
            session.Undo(); check(!session.IsDirty && session.Project!.Document.Markers[0].U == 0.3, "Undo failed");
            session.Redo(); check(session.IsDirty && session.Project!.Document.Markers[0].U == 0.8, "Redo failed");
            session.MarkSaved(); check(!session.IsDirty, "Save dirty state");
            Reject(() => session.Change(p => p.Document.Markers[0].V = -1), "Invalid editor command accepted");
            check(!session.IsDirty && session.Project!.Document.Markers[0].V == 0.7, "Failed command corrupted current draft");
            session.Change(p => p.Document.Markers.RemoveAt(0)); session.Undo();
            check(session.Project!.Document.Markers[0].Id == marker.Id && session.Project.Document.Markers[0].Screenshots.Count == 1, "Undo delete lost metadata");
            var writing = session.Project!;
            session.Change(p => p.Document.Title = "Edited while saving");
            session.MarkSaved(writing);
            check(session.IsDirty, "Background save must not mark newer edits as saved");

#endif
            string libraryDir = Path.Combine(directory, "library"); var library = new MapLibrary(libraryDir);
            library.Import(package, "gta3-de");
            string secondFile = FilePath("second.gstmap"); MapPackage.Save(secondFile, Project("second-game")); library.Import(secondFile, "second-game");
            string otherMap = FilePath("other-map.gstmap"); MapPackage.Save(otherMap, Project(map: "other-map")); library.Import(otherMap, "gta3-de");
            check(library.List("gta3-de").Count == 2 && library.List("second-game").Count == 1, "Map library mixed games/maps");
            library.Import(package, "gta3-de"); check(library.List("gta3-de").Count == 2, "Same identity import duplicated a map");
            Reject(() => library.Import(secondFile, "gta3-de"), "Wrong-game map installed");
            check(library.List("gta3-de").Count == 2, "Wrong-game import changed library");
            foreach (string f in Directory.GetFiles(libraryDir)) File.Delete(f); Directory.Delete(libraryDir);
            foreach (string f in Directory.GetFiles(prefsDir)) File.Delete(f); Directory.Delete(prefsDir);
        }
        finally
        {
            foreach (string f in files) if (File.Exists(f)) File.Delete(f);
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        Console.WriteLine("PASS maps: package roundtrip, unsafe archives, per-game progress/preferences, catalog, viewport, editor history");
    }
}
