using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockDiaryProgress(IReadOnlySet<string> CollectedClasses, int JournalEntries);
public sealed record BioShockQuestState(bool Active, bool Completed, bool? Hidden = null);
public sealed record BioShockQuestProgress(IReadOnlyDictionary<string, BioShockQuestState> Quests, string? ActiveQuest);

/// <summary>Reads the serialized ShockPlayer journal, never class-name presence in the package.</summary>
public static class BioShockDiaryReader
{
    public static BioShockDiaryProgress ReadFile(string path)
        => Read(ReadSaveBytes(path));

    public static byte[] ReadSaveBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 64 * 1024 * 1024) throw Bad();
        byte[] file = new byte[checked((int)stream.Length)];
        stream.ReadExactly(file);
        return file;
    }

    public static BioShockDiaryProgress Read(byte[] file)
        => ReadPackage(file).Journal();

    public static BioShockQuestProgress ReadQuests(byte[] file)
        => ReadPackage(file).Quests();

    private static Package ReadPackage(byte[] file)
    {
        BioShockSaveReader.Read(file);
        if (file.Length > 64 * 1024 * 1024) throw Bad();
        var groups = new List<(int Header, MemoryStream Data)>();
        int last = 0, total = 0;
        try
        {
            for (int i = BioShockSaveReader.HeaderSize; i < file.Length - 10; i++)
            {
                int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(i));
                if (length is < 6 or > 1048576 || length > file.Length - i - 4 || file[i + 4] != 0x78 || file[i + 5] != 0x9c) continue;
                if (i != last)
                {
                    if (groups.Count >= 64 || i < 67 || BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(i - 63)) != 0x8e9e2a83) throw Bad();
                    groups.Add((i - 67, new MemoryStream()));
                }
                using var input = new MemoryStream(file, i + 4, length, false);
                using var z = new ZLibStream(input, CompressionMode.Decompress);
                byte[] block = new byte[32769]; int count = 0, n;
                while (count < block.Length && (n = z.Read(block, count, block.Length - count)) > 0) count += n;
                if (count is 0 or > 32768 || (total += count) > 64 * 1024 * 1024) throw Bad();
                uint a = 1, b = 0;
                for (int k = 0; k < count; k++) { a = (a + block[k]) % 65521; b = (b + a) % 65521; }
                if (((b << 16) | a) != BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(i + length))) throw Bad();
                groups[^1].Data.Write(block, 0, count);
                last = i + 4 + length; i = last - 1;
            }
            if (groups.Count == 0 || last != file.Length) throw Bad();
            // Earlier packages can contain old level/player state. Only the final
            // package is authoritative; never union journals from different levels.
            var group = groups[^1];
            return new Package(file, group.Header, group.Data.ToArray());
        }
        finally { foreach (var g in groups) g.Data.Dispose(); }
    }

    public static IReadOnlyDictionary<string, string> ReadCatalogClasses(string localization)
    {
        static string Key(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
        var titles = new Dictionary<string, List<string>>();
        foreach (Match m in Regex.Matches(localization, @"(?ms)^\[([^\]\r\n]+)\]\r?\n(.*?)(?=^\[|\z)"))
        {
            string body = m.Groups[2].Value;
            if (!body.Contains("CreatorFriendlyName=") || !body.Contains("Entry=")) continue;
            var title = Regex.Match(body, "(?m)^FriendlyName=\"([^\"]+)\"");
            if (!title.Success) continue;
            string key = Key(title.Groups[1].Value);
            if (!titles.TryGetValue(key, out var list)) titles[key] = list = [];
            list.Add(m.Groups[1].Value);
        }
        var result = new Dictionary<string, string>();
        foreach (var entry in BioShockProgressCatalog.Diaries)
        {
            string key = Key(entry.Title switch { "Meeting Fontaine" => "Meeting With Fontaine", "Lazarus Vector" => "The Lazarus Vector", _ => entry.Title });
            if (titles.TryGetValue(key, out var matches) && matches.Count == 1) result.Add(entry.Id, matches[0]);
        }
        return result;
    }

    private static InvalidDataException Bad() => new("Неподдерживаемая или повреждённая структура журнала BioShock.");

    private sealed class Package
    {
        private readonly byte[] _data;
        private readonly string[] _names;
        private readonly List<(string Class, string Name)> _imports = [];
        private readonly List<(int Class, string Name, int Offset, int Size)> _exports = [];
        private int _p;

        public Package(byte[] file, int header, byte[] data)
        {
            _data = data;
            int H(int n) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(header + n));
            int Count(int n) { int value = H(n); if (value is < 0 or > 200000) throw Bad(); return value; }
            int Offset(int n) { int value = H(n) - 64; if (value < 0 || value >= data.Length) throw Bad(); return value; }
            _p = Offset(19); _names = new string[Count(15)];
            for (int i = 0; i < _names.Length; i++)
            {
                int len = Compact(); if (len is < 1 or > 4096) throw Bad();
                Need(len * 2 + 8);
                if (data[_p + len * 2 - 2] != 0 || data[_p + len * 2 - 1] != 0) throw Bad();
                _names[i] = Encoding.Unicode.GetString(data, _p, (len - 1) * 2); _p += len * 2 + 8;
            }
            if (_p != Offset(35)) throw Bad();
            for (int i = 0; i < Count(31); i++) { Name(); string cls = Name(); Int(); _imports.Add((cls, Name())); }
            if (_p != Offset(27)) throw Bad();
            for (int i = 0; i < Count(23); i++)
            {
                int cls = Compact(); Compact(); Int(); Int(); string name = Name(); Int(); Int();
                int size = Compact(), offset = size == 0 ? 0 : Compact() - 64; Int();
                if (size < 0 || size > data.Length || (size > 0 && (offset < 0 || offset > data.Length - size))) throw Bad();
                _exports.Add((cls, name, offset, size));
            }
        }

        private void Need(int n) { if (n < 0 || _p < 0 || _p > _data.Length - n) throw Bad(); }
        private int Int() { Need(4); int v = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(_p)); _p += 4; return v; }
        private int Byte() { Need(1); return _data[_p++]; }
        private int Compact()
        {
            int first = Byte(), value = first & 63, shift = 6;
            if ((first & 64) != 0)
            {
                int next;
                do { if (shift > 27) throw Bad(); next = Byte(); value |= (next & 127) << shift; shift += 7; } while ((next & 128) != 0);
            }
            if (value < 0) throw Bad();
            return (first & 128) == 0 ? value : -value;
        }
        private string Name()
        {
            int index = Compact(), extra = Int();
            if (index < 0 || index >= _names.Length || extra < 0) throw Bad();
            return _names[index] + (extra == 0 ? "" : $"#{extra - 1}");
        }
        private string ObjectName(int index)
        {
            if (index < 0 && index >= -_imports.Count) return _imports[-index - 1].Name;
            if (index > 0 && index <= _exports.Count) return _exports[index - 1].Name;
            throw Bad();
        }

        public BioShockQuestProgress Quests()
        {
            var managers = _exports.Where(e => e.Class != 0 && ObjectName(e.Class) == "QuestManager" && e.Size > 0).ToArray();
            if (managers.Length != 1) throw Bad();
            string? activeQuest = null;
            var manager = Properties(managers[0].Offset, managers[0].Size, allowNativeTail: true);
            if (manager.TryGetValue("ActiveQuest", out int active) && active != 0)
            {
                if (active < 1 || active > _exports.Count || ObjectName(_exports[active - 1].Class) != "Quest") throw Bad();
                activeQuest = _exports[active - 1].Name.Replace("#", "");
            }
            var result = new Dictionary<string, BioShockQuestState>(StringComparer.OrdinalIgnoreCase);
            var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in _exports.Where(e => e.Class != 0 && ObjectName(e.Class) == "Quest" && e.Size > 0))
            {
                try
                {
                    var props = Properties(e.Offset, e.Size);
                    bool completed = props.GetValueOrDefault("Completed") == 1;
                    bool isActive = props.GetValueOrDefault("Active") == 1;
                    string id = e.Name.Replace("#", "");
                    if (isActive && completed) throw Bad();
                    if (ambiguous.Contains(id)) continue;
                    if (!result.TryAdd(id, new(isActive, completed, props.TryGetValue("Hidden", out int hidden) ? hidden == 1 : null))) { result.Remove(id); ambiguous.Add(id); }
                }
                catch (InvalidDataException) { /* Unsupported individual records stay unknown. */ }
            }
            if (activeQuest is not null && (!result.TryGetValue(activeQuest, out var state) || !state.Active || state.Completed)) throw Bad();
            return new(result, activeQuest);
        }

        private Dictionary<string, int> Properties(int offset, int size, bool allowNativeTail = false)
        {
            _p = offset;
            if (Int() != 4 || Int() != 3) throw Bad();
            int end = offset + size;
            var values = ReadProperties(end, 0);
            if (!allowNativeTail && _p != end) throw Bad();
            return values;
        }

        private Dictionary<string, int> ReadProperties(int end, int depth)
        {
            if (depth > 4) throw Bad();
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int fields = 0; fields < 1024 && _p < end; fields++)
            {
                string name = Name();
                if (name == "None") return values;
                int tag = Byte(), type = tag & 15;
                if (type == 10 || ((tag & 128) != 0 && type != 3)) throw Bad();
                int length = ((tag >> 4) & 7) switch
                {
                    0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16,
                    5 => Byte(), 6 => Byte() | (Byte() << 8), 7 => Int(), _ => throw Bad()
                };
                if (length < 0 || (type != 3 && length > end - _p)) throw Bad();
                int value = 0;
                switch (type)
                {
                    case 3: value = (tag & 128) != 0 ? 1 : 0; break;
                    case 5: value = Compact(); break;
                    case 6: Name(); break;
                    case 9:
                        int count = Compact();
                        if (count is < 0 or > 2048) throw Bad();
                        for (int i = 0; i < count; i++)
                        {
                            if (name == "TopLevelQuests" || name == "Children") Compact();
                            else if (name == "ReleventLevelLabel") Name();
                            else if (name == "QuestHints") ReadProperties(end, depth + 1);
                            else throw Bad();
                        }
                        break;
                    case 1: case 2: case 4: case 13:
                        _p += length; break;
                    default: throw Bad();
                }
                if (_p > end || !values.TryAdd(name, value)) throw Bad();
            }
            throw Bad();
        }

        public BioShockDiaryProgress Journal()
        {
            var players = _exports.Where(e => e.Class != 0 && ObjectName(e.Class) == "ShockPlayer" && e.Size > 0).ToArray();
            if (players.Length != 1) throw Bad();
            var player = players[0];
            var found = new List<BioShockDiaryProgress>();
            // Locate a tagged array within this object's bounded serialized range;
            // accept only a complete array of tagged JournalEntry structures.
            for (int start = player.Offset; start < player.Offset + player.Size - 10; start++)
            {
                _p = start;
                try
                {
                    if (Name() != "JournalEntries") continue;
                    int info = Byte();
                    if (info != 0x59 && info != 0x69) continue;
                    int length = Byte();
                    if (info == 0x69) length |= Byte() << 8;
                    int payload = _p;
                    if (length > player.Offset + player.Size - payload || length < 1) continue;
                    int count = Compact(); if (count is < 0 or > 1024) throw Bad();
                    var collected = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        if (Name() != "LogClass" || Byte() != 0x15) throw Bad();
                        int index = Compact();
                        if (index >= 0 || index < -_imports.Count || _imports[-index - 1].Class != "Class") throw Bad();
                        collected.Add(ObjectName(index));
                        if (Name() != "Played") throw Bad();
                        int tag = Byte(); if (tag != 0x53 && tag != 0xd3) throw Bad();
                        if (Byte() != 0 || Name() != "None") throw Bad();
                    }
                    // The stored size uses 4-byte FNames; remastered serializes a
                    // compact name index plus a 4-byte instance number instead.
                    // Validate the logical size independently of physical bytes.
                    int compactCountSize = count < 64 ? 1 : count < 8192 ? 2 : 3;
                    if (length != compactCountSize + count * 20 || _p > player.Offset + player.Size) throw Bad();
                    found.Add(new(collected, count));
                }
                catch (InvalidDataException) { }
            }
            if (found.Count != 1) throw Bad();
            return found[0];
        }
    }
}
