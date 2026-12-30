using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Services;

namespace GameStatsTracker.Games.Gta3De.Readers;

/// <summary>Read-only named DE globals. No save offsets are inferred from runtime addresses.</summary>
public static class Gta3DeMissionReader
{
    public const int RuntimeReadLength = 0x1140; // Through IMPORT.SUB_FIRES_EXTING, including all four bytes.
    internal static IReadOnlyDictionary<string, (int Offset, int Type)> ReadSymbols(byte[] data)
    {
        var layout = Gta3DeSaveLayoutReader.Read(data);
        return ParseSymbols(ExpandMetadata(data.AsSpan(layout.Metadata.DataOffset, layout.Metadata.DataLength)));
    }
    private const int MaxMetadata = 16 * 1024 * 1024;

    public static IReadOnlyDictionary<string, int> ReadJumpSymbolOffsets(byte[] data)
    {
        var layout = Gta3DeSaveLayoutReader.Read(data);
        return ParseSymbols(ExpandMetadata(data.AsSpan(layout.Metadata.DataOffset, layout.Metadata.DataLength)))
            .Where(p => p.Key.Contains("USJ", StringComparison.Ordinal) && p.Value.Type == 0)
            .ToDictionary(p => p.Key, p => p.Value.Offset);
    }

    public static MissionSnapshot ReadSave(byte[] data, string source, string session)
    {
        var layout = Gta3DeSaveLayoutReader.Read(data);
        string text = ExpandMetadata(data.AsSpan(layout.Metadata.DataOffset, layout.Metadata.DataLength));
        var symbols = ParseSymbols(text);
        int start = layout.Scripts.DataOffset;
        int declared = Read32(data.AsSpan(start, layout.Scripts.DataLength), 0);
        if (declared < 8 || declared > layout.Scripts.DataLength - 12)
            throw new InvalidDataException("Некорректный размер ScriptSpace сохранения.");
        var globals = data.AsMemory(start + 12, declared - 8);
        foreach (var (name, value) in new[] { ("ONE_SIXTEENTH", 0.0625f), ("ONE_THIRTYSECOND", 0.03125f), ("ONE_SIXTYFOURTH", 0.015625f) })
        {
            if (!symbols.TryGetValue("MAIN." + name, out var symbol) || symbol.Type != 1 ||
                BitConverter.Int32BitsToSingle(Read32(globals.Span, symbol.Offset)) != value)
                throw new InvalidDataException("Не подтверждена база переменных миссий.");
        }
        int? ReadGlobal(string? name, int? unusedRuntimeOffset)
        {
            if (name is null || !symbols.TryGetValue(name, out var symbol) || symbol.Type != 0) return null;
            int raw = Read32(globals.Span, symbol.Offset);
            return raw is >= 0 and <= 1000000 ? raw : null;
        }
        int? medicBest = layout.Stats.DataLength == Gta3DeDetailedStatisticsReader.StatsLength
            ? Read32(data, layout.Stats.DataOffset + Gta3DeDetailedStatisticsReader.MedicBestSaveOffset) : null;
        return new(source, session, ReadMissions(ReadGlobal, medicBest));
    }

    public static IReadOnlyList<MissionProgress> ParseRuntime(byte[] scriptSpace, int? medicBest = null)
    {
        if (scriptSpace.Length < RuntimeReadLength || !scriptSpace.AsSpan(0, 3).SequenceEqual(new byte[] { 2, 0, 1 }))
            throw new InvalidDataException("Неизвестный runtime ScriptSpace миссий.");
        int? ReadGlobal(string? unusedSymbol, int? offset)
        {
            int? value = offset.HasValue ? Read32(scriptSpace, offset.Value) : null;
            if (value is < 0 or > 1000000) throw new InvalidDataException("Некорректный live-флаг миссии.");
            return value;
        }
        return ReadMissions(ReadGlobal, medicBest);
    }

    private static IReadOnlyList<MissionProgress> ReadMissions(Func<string?, int?, int?> global, int? medicBest)
    {
        var missions = new List<MissionProgress>(Gta3DeMissionCatalog.All.Count);
        foreach (var mission in Gta3DeMissionCatalog.All)
        {
            int? value = mission.Id switch
            {
                // The current ambulance attempt can reset or advance to 13 after completing level 12.
                "paramedic" => medicBest is >= 0 and <= 1000000 ? medicBest : null,
                "import-export" => CompletedLists(global("IMPORT.INDUSTRIAL_GARAGE_SLOTS_FILLED", 0xEC8),
                    global("IMPORT.SUBURBAN_GARAGE_SLOTS_FILLED", 0xF94), global("IMPORT.CRAN_ACTIVATED_BEFORE", 0x1074)),
                _ => global(mission.Symbol, mission.RuntimeOffset)
            };
            missions.Add(new(mission, value));
        }
        // The first race becomes replayable. Later missions prove it was won in this snapshot.
        int race = missions.FindIndex(m => m.Definition.Id == "courtney-1");
        if (race >= 0 && missions[race].IsCompleted != true && missions.Any(m =>
            (m.Definition.Id is "courtney-2" or "courtney-3" or "courtney-4") && m.IsCompleted == true))
            missions[race] = missions[race] with { Value = 1 };
        return missions.AsReadOnly();
    }

    private static int? CompletedLists(int? portland, int? shoreside, int? crane)
    {
        // DE sets CRAN_ACTIVATED_BEFORE after HAS_MILITARY_CRANE_COLLECTED_ALL_CARS (03EC).
        if (portland is not (>= 0 and <= 16) || shoreside is not (>= 0 and <= 16) || crane is not (0 or 1)) return null;
        return (portland == 16 ? 1 : 0) + (shoreside == 16 ? 1 : 0) + crane;
    }

    private static Dictionary<string, (int Offset, int Type)> ParseSymbols(string text)
    {
        var result = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        bool globals = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("//Globalvariables", StringComparison.Ordinal)) { globals = true; continue; }
            if (line.StartsWith("//EndGlobalvariables", StringComparison.Ordinal)) { globals = false; continue; }
            if (!globals || line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            var parts = line.Split(',');
            if (parts.Length != 6 || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset) ||
                !int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int type) || offset < 0 || offset % 4 != 0)
                throw new InvalidDataException("Повреждена таблица переменных миссий.");
            if (count != 1) continue;
            if (!result.TryAdd(parts[0].Trim() + "." + parts[1].Trim(), (offset, type)))
                throw new InvalidDataException("Повторное имя переменной миссии.");
        }
        return result;
    }

    private static string ExpandMetadata(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        int cursor = 0;
        while (cursor < data.Length)
        {
            if (data.Length - cursor < 32 || Read32(data, cursor) != unchecked((int)0x9E2A83C1))
                throw new InvalidDataException("Неизвестный контейнер METADATA.");
            long blockSize = Read64(data, cursor + 8), compressed = Read64(data, cursor + 16), expanded = Read64(data, cursor + 24);
            if (blockSize <= 0 || blockSize > MaxMetadata || compressed <= 0 || compressed > data.Length ||
                expanded <= 0 || expanded > MaxMetadata - output.Length)
                throw new InvalidDataException("Недопустимые размеры METADATA.");
            int count = (int)((expanded + blockSize - 1) / blockSize);
            long headerEnd = (long)cursor + 32 + count * 16L;
            if (headerEnd + compressed > data.Length) throw new InvalidDataException("Обрезана METADATA.");
            int position = (int)headerEnd;
            long totalCompressed = 0, totalExpanded = 0;
            for (int i = 0; i < count; i++)
            {
                long size = Read64(data, cursor + 32 + i * 16), length = Read64(data, cursor + 40 + i * 16);
                if (size <= 0 || size > compressed - totalCompressed || length <= 0 || length > expanded - totalExpanded)
                    throw new InvalidDataException("Повреждена таблица сжатия METADATA.");
                using var input = new MemoryStream(data.Slice(position, (int)size).ToArray());
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                byte[] buffer = new byte[(int)length];
                zlib.ReadExactly(buffer);
                if (zlib.ReadByte() != -1) throw new InvalidDataException("Превышен размер распакованной METADATA.");
                output.Write(buffer);
                position += (int)size; totalCompressed += size; totalExpanded += length;
            }
            if (totalCompressed != compressed || totalExpanded != expanded) throw new InvalidDataException("Не совпадают размеры METADATA.");
            cursor = position;
        }
        byte[] payload = output.ToArray();
        if (Read32(payload, 0) != payload.Length - 4) throw new InvalidDataException("Некорректная длина текста METADATA.");
        return Encoding.Latin1.GetString(payload, 4, payload.Length - 4);
    }

    private static int Read32(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset > data.Length - 4) throw new InvalidDataException("Поле миссии вне границ данных.");
        return BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
    }
    private static long Read64(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset > data.Length - 8) throw new InvalidDataException("Таблица METADATA вне границ данных.");
        return BinaryPrimitives.ReadInt64LittleEndian(data.Slice(offset, 8));
    }
}
