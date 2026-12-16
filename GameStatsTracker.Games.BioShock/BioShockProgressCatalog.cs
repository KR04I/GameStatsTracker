namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockProgressEntry(string Id, string Title, string Description, string Location);

public static class BioShockProgressCatalog
{
    public static IReadOnlyList<BioShockProgressEntry> Diaries { get; } = LoadDiaries();
    public static IReadOnlyDictionary<string, string> DiaryClasses { get; } = LoadDiaryClasses();

    private static IReadOnlyDictionary<string, string> LoadDiaryClasses()
    {
        using var stream = typeof(BioShockProgressCatalog).Assembly.GetManifestResourceStream("GameStatsTracker.Games.BioShock.Catalogs.diary-classes.txt")!;
        using var reader = new StreamReader(stream);
        var classes = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (classes.Length != Diaries.Count || classes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != classes.Length)
            throw new InvalidDataException("Повреждён встроенный каталог классов дневников BioShock.");
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(Diaries
            .Select((entry, index) => KeyValuePair.Create(entry.Id, classes[index])).ToDictionary());
    }

    private static IReadOnlyList<BioShockProgressEntry> LoadDiaries()
    {
        using var stream = typeof(BioShockProgressCatalog).Assembly.GetManifestResourceStream("GameStatsTracker.Games.BioShock.Catalogs.diaries.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select((title, index) => new BioShockProgressEntry($"diary-{index + 1:000}", title, "", DiaryLocation(index + 1))).ToArray();
    }

    private static string DiaryLocation(int number) => number switch
    {
        <= 2 => "Welcome to Rapture", <= 19 => "Medical Pavilion", <= 38 => "Neptune's Bounty",
        <= 41 => "Smugglers' Hideout", <= 57 => "Arcadia", <= 65 => "Farmer's Market",
        66 => "Arcadia", <= 81 => "Fort Frolic", <= 98 => "Hephaestus",
        <= 101 => "Rapture Central Control", <= 107 => "Olympus Heights", <= 113 => "Apollo Square",
        _ => "Point Prometheus"
    };

    // Presentation order only: parallel objectives/branches do not have a single
    // mandatory completion order. Never derive progress from this sequence.
    private static readonly IReadOnlyDictionary<string, int> StoryOrder = """
        GettoHigherGround ListenAtlas GetRadio KeepMoving FindWeapon EscapeTunnel RemoveDebris OverrideDoor
        MeetSurvivorsDeck1 GoToTheater BathroomWall UseCredits ShootTheLock GoToMedical
        LiftQuarantineA QuarantineKey LiftLocalQuarantine DestroySteinmanDebris FindTelekinesis ReturnToSteinmanDebris LiftQuarantineUpdate
        GoToFontaineFisheries GetTheCamera ResearchSplicers DeliverPhotos FindPassage GiveWeapons OpenSubDoors GoToTheSub
        RunToSubmarine GoToDeck3
        FindLangford GetRoseForLangford BringRoseToLangford BringRoseToLangfordUpdateA MeetLangford FindMPRFormula
        GoToMarket CraftMPR CraftMPRUpdateA GatherWater GatherWaterUpdateA GatherChloro GatherChloroUpdateA GatherEnzymes GatherEnzymesUpdateA
        ReturnToArcadia UseMPR ReleaseMPR ReleaseMPRUpdateA ReleaseMPRUpdateB ReleaseMPRUpdateC SealAmbushDoor DefendMPRAmbush GoToDeck4
        FindCohen GoToFleetHall TakeFirstPhoto ReplaceFirstPhoto ReplaceThreeMorePhotos
        KillCobb KillCobbUpdateA KillCobbUpdateB KillFinnegan KillFinneganUpdateA KillFinneganUpdateB
        KillRodriguez KillRodriguezA KillRodriguezUpdateA KillRodriguezUpdateB SurviveOutburst LeaveRec GoToDeck5
        GoToCentralControl GoToHeatLoss OverloadGenerator HeatLossMonitoring GoToWorkshops FindEMPBomb FindEMPBombUpdate AssembleBomb
        FindIonicGel InstallIonicGel FindNitroglycerin InstallNitroglycerin FindR34Wires FindR34WiresUpdate InstallR34Wires PickupBomb PlaceBomb RedirectSteam ReturnToRyan
        KillRyan Escape SaveYourself SearchSuChong Get1stDose Get1stDoseUpdated UsePlasmidMachine Get2ndDoseAtLab Get2ndDoseAtTen Get2ndDoseAtTenUpdated FindFontaine GoToBathysphere
        PursueAtlas SearchProtector BecomeAProtector ProtectorSmell ProtectorSpeech ProtectorSuit FindPheremoneSamples UseVoiceboxMachine GetHelmet GetBodysuit GetBoots GetBoots2 ReturnToTesting
        GetAGatherer EscortGathererToEnd GetGathererTool ElevatorToBoss DefeatAtlas
        Deck2AllLittleOnes Deck2FindAllPlasmids Deck5AllLittleOnes Deck5FindAllPlasmids Deck6AllLittleOnes Deck6FindAllPlasmids
        CRCSister CRCSister2 CRCRoses CRDSister CRDRoses CREEntry CREShocks CRESister CRESisterUpdate CRERoses
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index, StringComparer.OrdinalIgnoreCase);

    // Titles/descriptions/identities always come from the installed game's registry.
    // The complete registry is deliberately retained for diagnostics and runtime
    // validation. Legacy provisional classification only; the progress window uses
    // Quest.Hidden from the current snapshot, never this heuristic.
    public static bool IsVisibleStoryQuest(string id)
    {
        if (id.StartsWith("CR", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Deck", StringComparison.OrdinalIgnoreCase)) return false;
        // Explicit intro-only exclusions. A name suffix is NOT a visibility flag:
        // LiftQuarantineA and narrative Update variants can be real current goals.
        return !new[] { "ListenAtlas", "GetRadio", "KeepMoving", "FindWeapon", "EscapeTunnel", "RemoveDebris", "OverrideDoor" }
            .Contains(id, StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<BioShockProgressEntry> ReadStoryQuests(string configuration) =>
        ReadQuests(configuration).Where(e => IsVisibleStoryQuest(e.Id)).ToArray();

    public static IReadOnlyList<BioShockProgressEntry> ReadQuests(string configuration)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? current = null;
        foreach (string line in configuration.Replace("\r", "").Split('\n'))
        {
            string value = line.Trim();
            // IBF embeds INI members after a binary filename/length header. Its first
            // section shares that header's line; ordinary INI sections start at zero.
            int sectionStart = value.IndexOf('[');
            if (sectionStart > 0 && value.AsSpan(0, sectionStart).Contains('\0')) value = value[sectionStart..];
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                string name = value[1..^1];
                if (!sections.TryGetValue(name, out current)) sections[name] = current = [];
            }
            else if (current is not null && !value.StartsWith(';')) current.Add(value);
        }
        if (!sections.TryGetValue("ShockGame.QuestManager", out var registry)) throw new InvalidDataException("Реестр заданий BioShock не найден.");
        var listed = registry.Where(l => l.StartsWith("QuestNames=", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[11..].Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(sections.ContainsKey).Select(id =>
            {
                string Get(string key) => sections[id].FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim().Trim('"').Replace("\\n", "\n") ?? "";
                return new BioShockProgressEntry(id, Get("FriendlyName"), Get("Description"), Get("LevelFriendlyName"));
            }).Where(e => !string.IsNullOrWhiteSpace(e.Title)).ToArray();

        return listed.OrderBy(e => StoryOrder.GetValueOrDefault(e.Id, int.MaxValue)).ToArray();
    }

    public static string? FindConfiguration()
    {
        var roots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "Steam", "steamapps", "common", "BioShock Remastered"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps", "common", "BioShock Remastered"));
        return roots.Select(r => Path.Combine(r, "ContentBaked", "pc", "ConfigINI.IBF")).FirstOrDefault(File.Exists);
    }
}
