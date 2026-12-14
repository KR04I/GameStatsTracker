using System.Buffers.Binary;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.DevTools;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Maps.Core;

internal static class BioShockChecks
{
    public static void Run(Action<bool, string> check)
    {
        var bytes = new byte[BioShockSaveReader.HeaderSize];
        "RGMH"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);
        Encoding.Unicode.GetBytes("Bioshock").CopyTo(bytes, 40);
        Encoding.Unicode.GetBytes("2-Fisheries - 1/20/2023 20:53:57").CopyTo(bytes, 2088);
        var metadata = BioShockSaveReader.Read(bytes);
        check(metadata.LevelId == "2-Fisheries" && metadata.LevelTitle == "Дары Нептуна", "BioShock header level");
        check(metadata.Caption.EndsWith("20:53:57"), "BioShock preserves save caption");
        var welcome = (byte[])bytes.Clone();
        Array.Clear(welcome, 2088, 2048);
        Encoding.Unicode.GetBytes("1-Welcome - 12/13/2026 18:24:26").CopyTo(welcome, 2088);
        var welcomeMetadata = BioShockSaveReader.Read(welcome);
        check(welcomeMetadata.LevelId == "1-Welcome" && welcomeMetadata.LevelTitle == "Добро пожаловать в Восторг",
            "BioShock Legacy Welcome to Rapture header");
        check(BioShockSaveReader.LevelTitle("1-WELCOME") == welcomeMetadata.LevelTitle, "BioShock level lookup ignores case");
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, true))
            zlib.Write(Encoding.Unicode.GetBytes("Med_Sb_BathroomWall\0Head to Medical!"));
        using var sample = new MemoryStream();
        sample.Write(welcome);
        sample.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0, 73, 69, 78, 68, 0, 0, 0, 0 });
        byte[] length = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(length, (int)compressed.Length);
        sample.Write(length); sample.Write(compressed.ToArray());
        var analysis = BioShockSaveAnalyzer.Analyze(sample.ToArray());
        check(analysis.CandidateBlocks == 1 && analysis.References.Contains("Med_Sb_BathroomWall") && analysis.References.Contains("Head to Medical!"), "BioShock diagnostic decompression and Unicode references");
        var badChecksum = sample.ToArray(); badChecksum[^1] ^= 1;
        check(BioShockSaveAnalyzer.Analyze(badChecksum).CandidateBlocks == 0, "BioShock rejects corrupted zlib checksum");
        check(analysis.ToString().Contains("НЕ список"), "BioShock diagnostic does not claim collected state");
        try { BioShockDiaryReader.Read(sample.ToArray()); check(false, "BioShock rejects compressed text without package tables"); }
        catch (InvalidDataException) { check(true, "BioShock rejects compressed text without package tables"); }
        var mapped = BioShockDiaryReader.ReadCatalogClasses("[Med_Cf_WishUWereHere]\nEntry=(test)\nCreatorFriendlyName=author\nFriendlyName=\"New Year's Eve Alone\"\n[Radio]\nFriendlyName=\"Hole in Bathroom Wall\"\n");
        check(mapped.Count == 1 && mapped["diary-001"] == "Med_Cf_WishUWereHere", "BioShock catalog requires diary metadata, not just matching title");
        Reject(bytes[..100]);
        var corrupt = (byte[])bytes.Clone(); corrupt[0] = 0; Reject(corrupt);
        corrupt = (byte[])bytes.Clone(); corrupt[8] = 0; Reject(corrupt);
        corrupt = (byte[])bytes.Clone(); corrupt[40] = 0; Reject(corrupt);
        corrupt = (byte[])bytes.Clone(); Array.Clear(corrupt, 2088, 2048); Reject(corrupt);
        check(BioShockSaveReader.LevelTitle("future-level") == "future-level", "BioShock unknown level preserved");
        check(BioShockProgressCatalog.Diaries.Count == 122 && BioShockProgressCatalog.Diaries.Select(d => d.Id).Distinct().Count() == 122, "BioShock full reference diary list");
        var questCatalog = BioShockProgressCatalog.ReadQuests("[ShockGame.QuestManager]\r\nQuestNames=GoToMedical\r\n[GoToMedical]\r\nFriendlyName=Head to Medical!\r\nDescription=Reach Medical.\r\nLevelFriendlyName=Welcome");
        check(questCatalog.Count == 1 && questCatalog[0].Id == "GoToMedical" && questCatalog[0].Description == "Reach Medical.", "BioShock quest configuration parser");
        check(BioShockProgressWindow.Appearance(GameObjectStatus.Completed, false).Color == "#45C987", "BioShock collected diary green");
        check(BioShockProgressWindow.Appearance(GameObjectStatus.Discovered, true).Color == "#F4CD55", "BioShock active quest yellow");
        check(BioShockProgressWindow.Appearance(GameObjectStatus.Available, true).Label == "Не активно" && BioShockProgressWindow.Appearance(GameObjectStatus.Unknown, true).Label.Contains("Нет данных"), "BioShock unknown is distinct from inactive");
        var mapCatalog = BioShockGame.CreateCatalog();
        check(mapCatalog.GameId == "bioshock-legacy" && mapCatalog.Version == 1 && mapCatalog.Objects.Count == 122 &&
            mapCatalog.Objects.All(o => o.Kind == "audio-diary") && mapCatalog.Objects.Select(o => o.ObjectId).Distinct().Count() == 122,
            "BioShock map catalog uses all verified stable diary identities");
        check(mapCatalog.Objects[0].ObjectId == "diary-001" && mapCatalog.Objects[0].Title.Contains("New Year's Eve Alone") &&
            mapCatalog.Objects[0].Title.Contains("Welcome to Rapture"), "BioShock map diary title and location");
        var map = new MapDocument { GameId = BioShockGame.Id };
        var marker = new MapMarker { Binding = new("audio-diary", "diary-001", mapCatalog.Version) };
        map.Markers.Add(marker);
        check(MapValidation.CheckCatalog(map, mapCatalog, false).Count == 0, "BioShock diary marker catalog validation");
        var diaryState = GameStateSnapshot.Create(BioShockGame.Id, "test", "save", StatisticsAvailability.Ready, "",
            [KeyValuePair.Create(new GameObjectKey("audio-diary", "diary-001"), GameObjectStatus.Completed)]);
        check(MarkerState.Resolve(map, marker, diaryState) == GameObjectStatus.Completed, "BioShock collected diary map marker completed");
        check(MarkerState.Resolve(map, marker, diaryState with { Availability = StatisticsAvailability.Unavailable }) == GameObjectStatus.Unknown &&
            MarkerState.Resolve(map, marker, diaryState with { GameId = "gta3-de" }) == GameObjectStatus.Unknown,
            "BioShock diary marker rejects unavailable or different-game progress");
        var earlier = GameStateSnapshot.Create(BioShockGame.Id, "earlier", "save", StatisticsAvailability.Ready, "",
            [KeyValuePair.Create(new GameObjectKey("audio-diary", "diary-001"), GameObjectStatus.Available)]);
        check(MarkerState.Resolve(map, marker, earlier) == GameObjectStatus.Available, "BioShock diary marker supports save rollback");

        var states = new GameObjectStateStore();
        var window = new BioShockWindow(states); window.Show(); Dispatcher.UIThread.RunJobs();
        check(window.GetVisualDescendants().OfType<Button>().Any(b => b.Content?.ToString() == "Открыть интерактивные карты"), "BioShock map navigation");
        window.Close(); Dispatcher.UIThread.RunJobs();
        var progress = new BioShockProgressWindow(states, BioShockProgressCatalog.Diaries, false);
        progress.Show(); Dispatcher.UIThread.RunJobs();
        check(progress.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "New Year's Eve Alone"), "BioShock diary list window");
        progress.Close();
        var diagnostics = new BioShockDiagnosticsWindow(); diagnostics.Show(); Dispatcher.UIThread.RunJobs();
        check(diagnostics.GetVisualDescendants().OfType<Button>().Count() == 3, "BioShock read-only diagnostics controls");
        diagnostics.Close();

        void Reject(byte[] data)
        {
            bool rejected = false;
            try { BioShockSaveReader.Read(data); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "BioShock rejects malformed metadata");
        }
    }

    public static void RunLocal(Action<bool, string> check)
    {
        var paths = Directory.GetFiles(BioShockGame.SaveDirectory, "*.bsb");
        string configuration = BioShockProgressCatalog.FindConfiguration() ?? throw new Exception("Local BioShock configuration missing");
        var quests = BioShockProgressCatalog.ReadQuests(File.ReadAllText(configuration));
        var diaryProgress = BioShockDiaryReader.Read(File.ReadAllBytes(paths.OrderByDescending(File.GetLastWriteTimeUtc).First()));
        var questProgress = BioShockDiaryReader.ReadQuests(File.ReadAllBytes(paths.OrderByDescending(File.GetLastWriteTimeUtc).First()));
        Console.WriteLine($"BioShock quests: {questProgress.Quests.Count}; active={questProgress.ActiveQuest}; completed={string.Join(",", questProgress.Quests.Where(q => q.Value.Completed).Select(q => q.Key))}");
        var diaryCatalog = BioShockDiaryReader.ReadCatalogClasses(File.ReadAllText(Path.Combine(Path.GetDirectoryName(configuration)!, "Localizedint.lbf")));
        check(diaryCatalog.Count == 122, "BioShock installed localization maps all 122 diary IDs uniquely");
        check(diaryCatalog["diary-001"] == "Med_Cf_WishUWereHere" && diaryCatalog["diary-002"] == "Med_Sb_BathroomWall", "BioShock verified first diary class mappings");
        string preserved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "opencode", "bioshock-objective-baseline-20261213-195928");
        if (Directory.Exists(preserved))
        {
            foreach (var sample in new[] { ("12_13_2026_20_10_38.bsb", "MeetSurvivorsDeck1"), ("12_13_2026_20_19_2.bsb", (string?)null), ("12_13_2026_20_21_11.bsb", "GoToMedical"), ("12_13_2026_20_10_38.bsb", "MeetSurvivorsDeck1") })
            {
                var progress = BioShockDiaryReader.ReadQuests(File.ReadAllBytes(Path.Combine(preserved, sample.Item1)));
                check(progress.ActiveQuest == sample.Item2, $"BioShock actual active quest and rollback {sample.Item1}");
                check(progress.Quests.Count == 138, $"BioShock complete serialized quest table {sample.Item1}");
                check(progress.Quests["EscapeTunnel"].Completed, "BioShock explicit completion flag");
                check(!progress.Quests["GetRadio"].Completed && !progress.Quests["GetRadio"].Active, "BioShock no completion inferred from chronology");
                check(progress.Quests["MeetSurvivorsDeck1"].Completed == (sample.Item2 != "MeetSurvivorsDeck1"), "BioShock narrative replacement follows game completion flag");
            }
            foreach (var sample in new[] { ("12_13_2026_19_59_22.bsb", 0), ("12_13_2026_20_5_11.bsb", 1), ("12_13_2026_20_10_38.bsb", 2), ("12_13_2026_19_59_22.bsb", 0) })
            {
                var journal = BioShockDiaryReader.ReadFile(Path.Combine(preserved, sample.Item1));
                check(diaryCatalog.Values.Count(journal.CollectedClasses.Contains) == sample.Item2, $"BioShock journal checkpoint and rollback {sample.Item1}");
            }
            var truncated = File.ReadAllBytes(Path.Combine(preserved, "12_13_2026_20_10_38.bsb"));
            try { BioShockDiaryReader.Read(truncated[..^10]); check(false, "BioShock truncated journal rejected"); }
            catch (InvalidDataException) { check(true, "BioShock truncated journal rejected"); }
            truncated[^1] ^= 1;
            try { BioShockDiaryReader.Read(truncated); check(false, "BioShock corrupted journal rejected"); }
            catch (InvalidDataException) { check(true, "BioShock corrupted journal rejected"); }
            try { BioShockDiaryReader.ReadQuests(truncated); check(false, "BioShock corrupted quest source rejected"); }
            catch (InvalidDataException) { check(true, "BioShock corrupted quest source rejected"); }
        }
        Console.WriteLine($"BioShock journal: {diaryProgress.JournalEntries}; {string.Join(", ", diaryProgress.CollectedClasses)}");
        check(quests.Any(q => q.Id == "GoToMedical" && q.Title == "Head to Medical!"), "Local BioShock quest registry");
        Console.WriteLine($"BioShock installed quest catalog: {quests.Count} entries");
        check(paths.Length > 0, "Local BioShock saves exist");
        foreach (var path in paths)
        {
            var before = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path));
            var result = BioShockSaveReader.ReadFile(path);
            check(result.LevelId.Length > 0, "Local BioShock metadata: " + Path.GetFileName(path));
            check(before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))), "BioShock save unchanged");
        }
        var expected = paths.OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(Path.GetFileName, StringComparer.Ordinal).First();
        var latest = BioShockDiagnostics.ReadLatestSave();
        var analysis = BioShockSaveAnalyzer.ReadFile(expected);
        check(analysis.Metadata == BioShockSaveReader.ReadFile(expected), "BioShock local diagnostic metadata");
        Console.WriteLine($"BioShock compressed diagnostics: {analysis.CandidateBlocks} blocks, {analysis.DecodedBytes} bytes; references only: {string.Join(", ", analysis.References)}");
        check(latest is not null && latest.Path == expected, "BioShock selects latest save by last write time");
        check(latest?.Metadata == BioShockSaveReader.ReadFile(expected), "BioShock latest metadata matches direct reader");
        Console.WriteLine($"PASS BioShock local: {paths.Length} saves; latest {Path.GetFileName(latest!.Path)}; {latest.Metadata.LevelId} — {latest.Metadata.LevelTitle}; {latest.Metadata.Caption}");
    }
}
