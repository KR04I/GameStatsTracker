using System.Buffers.Binary;
using System.Text;

namespace GameStatsTracker.Games.BioShock;

/// <summary>Display text only. Neither translated names nor language selection establish progress.</summary>
public sealed class BioShockLocalization
{
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> _members = new(StringComparer.OrdinalIgnoreCase);

    public static BioShockLocalization Read(byte[] bytes)
    {
        if (bytes.Length > 32 * 1024 * 1024) throw new InvalidDataException("Слишком большой архив локализации BioShock.");
        var result = new BioShockLocalization();
        int position = 0;
        while (position < bytes.Length)
        {
            int length = bytes[position++];
            if (length < 2 || length * 2 + 4 > bytes.Length - position) throw Bad();
            string name = Encoding.Unicode.GetString(bytes, position, (length - 1) * 2);
            int dot = name.LastIndexOf('.');
            if (bytes[position + length * 2 - 2] != 0 || bytes[position + length * 2 - 1] != 0 || dot < 1 ||
                name.Length - dot != 4 || !name[(dot + 1)..].All(char.IsAsciiLetter))
                throw Bad();
            name = name[..dot] + ".int";
            position += length * 2;
            int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(position)); position += 4;
            if (count < 0 || count > bytes.Length - position) throw Bad();
            var body = bytes.AsSpan(position, count);
            string text;
            try
            {
                if (body.StartsWith(new byte[] { 0xff, 0xfe })) text = new UnicodeEncoding(false, true, true).GetString(body[2..]);
                else if (body.StartsWith(new byte[] { 0xfe, 0xff })) text = new UnicodeEncoding(true, true, true).GetString(body[2..]);
                else text = new UTF8Encoding(false, true).GetString(body.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? body[3..] : body);
            }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("Неизвестная кодировка локализации BioShock.", ex); }
            position += count;
            var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string>? section = null;
            foreach (string line in text.Replace("\r", "").Split('\n'))
            {
                string value = line.Trim();
                if (value.StartsWith('[') && value.EndsWith(']'))
                {
                    string key = value[1..^1];
                    if (!sections.TryGetValue(key, out section)) sections[key] = section = new(StringComparer.OrdinalIgnoreCase);
                }
                else if (section is not null && !value.StartsWith(';'))
                {
                    int equals = value.IndexOf('=');
                    if (equals > 0) section[value[..equals].Trim()] = value[(equals + 1)..].Trim().Trim('"').Replace("\\n", "\n");
                }
            }
            if (!result._members.TryAdd(name, sections)) throw Bad();
        }
        return result;
    }

    private static InvalidDataException Bad() => new("Повреждён или не поддерживается архив локализации BioShock.");

    private string Text(string member, string id, string key, string fallback)
    {
        if (_members.TryGetValue(member, out var sections) && sections.TryGetValue(id, out var fields) &&
            fields.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)) return value;
        return fallback;
    }

    public IReadOnlyList<BioShockProgressEntry> Diaries() => BioShockProgressCatalog.Diaries.Select(entry =>
    {
        string id = BioShockProgressCatalog.DiaryClasses[entry.Id];
        return entry with { Title = Text("ShockDesignerClasses.int", id, "FriendlyName", entry.Title),
            Location = Text("ShockDesignerClasses.int", id, "RelevantLevel", entry.Location) };
    }).ToArray();

    public IReadOnlyList<BioShockProgressEntry> Quests(IReadOnlyList<BioShockProgressEntry> original) => original.Select(entry => entry with
    {
        Title = Text("Quests.int", entry.Id, "FriendlyName", entry.Title),
        Description = Text("Quests.int", entry.Id, "Description", entry.Description),
        Location = Text("Quests.int", entry.Id, "LevelFriendlyName", entry.Location)
    }).ToArray();

    public static string DetectLanguage(string configuration)
    {
        bool engine = false;
        foreach (string line in configuration.Replace("\r", "").Split('\n'))
        {
            string value = line.Trim();
            if (value.StartsWith('[')) engine = value.Equals("[Engine.Engine]", StringComparison.OrdinalIgnoreCase);
            else if (engine && value.StartsWith("Language=", StringComparison.OrdinalIgnoreCase))
            {
                string code = value[9..].Trim().ToLowerInvariant();
                if (code.Length == 3 && code.All(char.IsAsciiLetter)) return code;
            }
        }
        return "int";
    }

    public static string GameLanguage()
    {
        string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BioshockHD", "Bioshock", "Bioshock.ini");
        return File.Exists(ini) ? DetectLanguage(File.ReadAllText(ini)) : "int";
    }
}
