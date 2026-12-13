namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockProgressEntry(string Id, string Title, string Description, string Location);

public static class BioShockProgressCatalog
{
    public static IReadOnlyList<BioShockProgressEntry> Diaries { get; } = LoadDiaries();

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

    // Read the installed game's own quest registry; no inferred progression order or flags.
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
        return registry.Where(l => l.StartsWith("QuestNames=", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[11..].Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(sections.ContainsKey).Select(id =>
            {
                string Get(string key) => sections[id].FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim().Trim('"').Replace("\\n", "\n") ?? "";
                return new BioShockProgressEntry(id, Get("FriendlyName"), Get("Description"), Get("LevelFriendlyName"));
            }).Where(e => !string.IsNullOrWhiteSpace(e.Title)).ToArray();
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
