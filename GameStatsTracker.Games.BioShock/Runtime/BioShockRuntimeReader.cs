using System.Buffers.Binary;
using System.Text;

namespace GameStatsTracker.Games.BioShock.Runtime;

/// <summary>Explicitly read-only, also usable with synthetic memory in regression checks.</summary>
public interface IBioShockMemory
{
    uint ModuleBase { get; }
    byte[] Read(uint address, int length);
}

public sealed record BioShockRuntimeProgress(string SessionId, string LevelId,
    BioShockDiaryProgress Diaries, BioShockQuestProgress? Quests);

/// <summary>Current Steam build only. Never scans for a leftover ShockPlayer or unions journals.</summary>
public sealed class BioShockRuntimeReader(IBioShockMemory memory)
{
    public const int ModuleSize = 28917760;
    public const string ExecutableHash = "18D4543E888DFAC47413B3D78E389D3D52281CD72E98E9FD733B4364B77EE14D";
    public const uint EngineRva = 0x1885DE4;
    public const uint NamesRva = 0x1897F14;
    public const uint ObjectsRva = 0x1897E5C;
    private readonly Dictionary<uint, string> _names = [];
    private ArrayHeader _nameTable, _objectTable;

    private static InvalidDataException Bad() => new("BioShock: игровая сессия меняется или структура памяти не подтверждена.");
    private byte[] Read(uint p, int n)
    {
        if (p < 0x10000 || n < 0 || n > 4 * 1024 * 1024 || (ulong)p + (uint)n > uint.MaxValue) throw Bad();
        byte[] bytes = memory.Read(p, n);
        if (bytes.Length != n) throw Bad();
        return bytes;
    }
    private uint U(uint p) => BinaryPrimitives.ReadUInt32LittleEndian(Read(p, 4));
    private static uint U(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset));
    private readonly record struct ArrayHeader(uint Data, int Count, int Capacity);
    private ArrayHeader Array(uint p, int maximum)
    {
        byte[] b = Read(p, 12);
        var a = new ArrayHeader(U(b, 0), (int)U(b, 4), (int)U(b, 8));
        if (a.Count < 0 || a.Count > maximum || a.Capacity < a.Count || a.Capacity > maximum || (a.Count > 0 && a.Data < 0x10000)) throw Bad();
        return a;
    }
    private string Name(uint index)
    {
        if (index >= _nameTable.Count) throw Bad();
        if (_names.TryGetValue(index, out string? value)) return value;
        uint entry = U(_nameTable.Data + index * 4);
        var text = new StringBuilder();
        for (uint i = 0; i < 256; i++)
        {
            ushort c = BinaryPrimitives.ReadUInt16LittleEndian(Read(entry + 16 + i * 2, 2));
            if (c == 0) { value = text.ToString(); _names.Add(index, value); return value; }
            if (char.IsControl((char)c)) throw Bad();
            text.Append((char)c);
        }
        throw Bad();
    }
    private byte[] Object(uint p, string? expected = null)
    {
        byte[] b = Read(p, 52);
        uint index = U(b, 4);
        if (index >= _objectTable.Count || U(_objectTable.Data + index * 4) != p) throw Bad();
        if (expected is not null && Name(U(Object(U(b, 48)), 40)) != expected) throw Bad();
        return b;
    }
    private string ObjectName(uint p) => Name(U(Object(p), 40));
    private string QuestId(byte[] b)
    {
        uint instance = U(b, 44);
        if (instance > 10000) throw Bad();
        return Name(U(b, 40)) + (instance == 0 ? "" : (instance - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    private readonly record struct Roots(uint Engine, uint Client, uint Viewport, uint Controller, uint Player, uint Level, uint Package);
    private Roots Current()
    {
        uint engine = U(memory.ModuleBase + EngineRva); Object(engine, "GameEngine");
        uint client = U(engine + 0x4C); Object(client, "WindowsClient");
        uint viewport = U(client + 0xCC); Object(viewport, "WindowsViewport");
        uint controller = U(viewport + 0x48); Object(controller, "ShockPlayerController");
        uint player = U(controller + 0x450); byte[] pawn = Object(player, "ShockPlayer");
        uint level = U(engine + 0x118); byte[] levelObject = Object(level, "Level");
        uint package = U(pawn, 28); Object(package, "Package");
        // Both actors must belong to the engine's current world, with reciprocal possession.
        if (U(player + 0xFC) != level || U(controller + 0xFC) != level || U(player + 0x450) != controller || U(levelObject, 28) != package ||
            (U(player + 0xCC) & 0x200) != 0 || (U(controller + 0xCC) & 0x200) != 0) throw Bad();
        return new(engine, client, viewport, controller, player, level, package);
    }

    public BioShockRuntimeProgress Read(string processSession)
    {
        _names.Clear();
        _nameTable = Array(memory.ModuleBase + NamesRva, 200000);
        _objectTable = Array(memory.ModuleBase + ObjectsRva, 500000);
        Roots roots = Current();
        string level = ObjectName(roots.Package);
        if (!System.Text.RegularExpressions.Regex.IsMatch(level, @"^\d-[A-Za-z0-9_-]+$")) throw Bad();
        ArrayHeader journal = Array(roots.Player + 0xB40, 4096);
        byte[] entries = journal.Count == 0 ? [] : Read(journal.Data, journal.Count * 8);
        var collected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < journal.Count; i++)
        {
            uint logClass = U(entries, i * 8);
            // Played is a listening flag, not proof of collection. Membership is proof.
            if (U(entries, i * 8 + 4) > 1) throw Bad();
            collected.Add(Name(U(Object(logClass, "Class"), 40)));
        }
        BioShockQuestProgress? quests = null;
        try { quests = ReadQuests(roots); }
        catch (InvalidDataException) { /* Unsupported quests must not destroy a valid journal. */ }
        if (Current() != roots || Array(roots.Player + 0xB40, 4096) != journal ||
            (entries.Length > 0 && !Read(journal.Data, entries.Length).SequenceEqual(entries)) ||
            Array(memory.ModuleBase + NamesRva, 200000) != _nameTable || Array(memory.ModuleBase + ObjectsRva, 500000) != _objectTable) throw Bad();
        return new($"{processSession}:{roots.Level:X8}:{roots.Controller:X8}:{roots.Player:X8}", level, new(collected, journal.Count), quests);
    }

    private BioShockQuestProgress ReadQuests(Roots roots)
    {
        uint manager = U(roots.Player + 0x94C); byte[] obj = Object(manager, "QuestManager");
        if (U(obj, 28) != roots.Package || U(manager + 0x4C) != roots.Player) throw Bad();
        // Native FName -> Quest map, not the +0x50 array of FNames.
        ArrayHeader map = Array(manager + 0x80, 2048);
        byte[] data = map.Count == 0 ? [] : Read(map.Data, map.Count * 16);
        uint active = U(manager + 0x74);
        string? activeId = null;
        var states = new Dictionary<string, BioShockQuestState>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var flags = new List<(uint Address, uint Completed, uint Active)>();
        for (int i = 0; i < map.Count; i++)
        {
            uint q = U(data, i * 16 + 12); byte[] quest = Object(q, "Quest");
            if (U(quest, 28) != roots.Package || U(data, i * 16 + 4) != U(quest, 40) || U(data, i * 16 + 8) != U(quest, 44)) throw Bad();
            string id = QuestId(quest);
            uint c = U(q + 0x104), a = U(q + 0x10C);
            flags.Add((q, c, a));
            bool completed = (c & 2) != 0, isActive = (a & 2) != 0;
            if (q == active) activeId = id;
            if (completed && isActive) { states.Remove(id); ambiguous.Add(id); continue; }
            if (ambiguous.Contains(id)) continue;
            if (!states.TryAdd(id, new(isActive, completed, (a & 1) != 0))) { states.Remove(id); ambiguous.Add(id); }
        }
        if (active != 0 && (activeId is null || !states.TryGetValue(activeId, out var s) || !s.Active || s.Completed)) throw Bad();
        if (U(roots.Player + 0x94C) != manager || U(manager + 0x74) != active || Array(manager + 0x80, 2048) != map ||
            (data.Length > 0 && !Read(map.Data, data.Length).SequenceEqual(data))) throw Bad();
        foreach (var f in flags) if (U(f.Address + 0x104) != f.Completed || U(f.Address + 0x10C) != f.Active) throw Bad();
        return new(states, activeId);
    }
}
