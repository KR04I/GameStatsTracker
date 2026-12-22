using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Runtime;

namespace GameStatsTracker.Games.Gta3De.Readers;

/// <summary>Researched 1.113 counters. Missing metrics are never fabricated from ammo or selected weapons.</summary>
public static class Gta3DeDetailedStatisticsReader
{
    private sealed record Field(string Id, string Name, int Rva, int SaveOffset);
    private static readonly Field[] Fields =
    [
        new("melee", "Убито членов банд кулаками или битой", 0x504CEE8, 0x1B0),
        new("taxi", "Перевезено пассажиров на такси", 0x5039454, 0xC0),
        // Stats +0xF0 is lives saved. The next two service totals also have per-island counters.
        new("criminals-total", "Полиция: преступников за всё прохождение", 0x503A560, 0xF4),
        new("fires-total", "Пожарный: пожаров за всё прохождение", 0x503A588, 0xFC),
        new("medic-best", "Медик: максимальный зарегистрированный уровень", 0x503A51C, 0xF8),
        // The pickup handler at 0x1024219 compares this DE counter with 20 for Escape Artist.
        new("bribes", "Использовано взяток для полиции", 0x503A5C4, 0x1A4),
        new("jumps", "Выполнено уникальных прыжков", 0x50388B8, 0xB0)
    ];
    // Named MAIN/IMPORT globals in revision-16 metadata; runtime base differs by eight bytes.
    private static readonly (string Id, string Name, int Offset)[] Regions =
    [
        ("police-portland", "Полиция: Портленд", 4364),
        ("police-staunton", "Полиция: Стонтон-Айленд", 4368),
        ("police-shoreside", "Полиция: Шорсайд-Вейл", 4372),
        ("fire-portland", "Пожарный: Портленд", 4396),
        ("fire-staunton", "Пожарный: Стонтон-Айленд", 4400),
        ("fire-shoreside", "Пожарный: Шорсайд-Вейл", 4404)
    ];

    public static DetailedStatisticsSnapshot Empty(string source) => new(source, false, Build(_ => null, _ => null, null));

    public static DetailedStatisticsSnapshot ReadSave(byte[] data, string source)
    {
        var layout = Gta3DeSaveLayoutReader.Read(data);
        if (layout.Stats.DataLength != 0x1D4) throw new InvalidDataException("Неизвестная структура Stats GTA III DE.");
        var symbols = Gta3DeMissionReader.ReadSymbols(data);
        (string Name, int Offset)[] expected =
        [
            ("IMPORT.IND_COPCAR_KILLS", 4364), ("IMPORT.COM_COPCAR_KILLS", 4368), ("IMPORT.SUB_COPCAR_KILLS", 4372),
            ("IMPORT.IND_FIRES_EXTING", 4396), ("IMPORT.COM_FIRES_EXTING", 4400), ("IMPORT.SUB_FIRES_EXTING", 4404),
            ("MAIN.FLAG_PLAYER_ON_AMBULANCE_MISSION", 1508), ("MAIN.FLAG_PLAYER_ON_FIRE_MISSION", 1516),
            ("MAIN.FLAG_PLAYER_ON_COP_MISSION", 1524), ("AMBULANCE.AMBULANCE_LEVEL", 5256),
            ("FIRETRUCK.FIRES_EXTINGUISHED", 5584), ("COPCAR.TOTAL_CRIMINALS_KILLED", 5764)
        ];
        foreach (var field in expected)
            if (!symbols.TryGetValue(field.Name, out var symbol) || symbol.Type != 0 || symbol.Offset != field.Offset)
                throw new InvalidDataException("Не подтверждена таблица переменных подробной статистики.");
        int declared = I32(data, layout.Scripts.DataOffset);
        if (declared < 8 || declared > layout.Scripts.DataLength - 12 || declared - 8 < 5944)
            throw new InvalidDataException("Повреждён ScriptSpace статистики.");
        int? Stat(int offset) => I32(data, layout.Stats.DataOffset + offset);
        int? Global(int offset) => I32(data, layout.Scripts.DataOffset + 12 + offset);
        var rows = Build(Stat, Global, I32(data, layout.PlayerInfo.DataOffset));
        return new(source, false, rows);
    }

    public static DetailedStatisticsSnapshot ReadRuntime(Gta3DeRuntimeProfile profile, Func<int, int, byte[]> read)
    {
        byte loading = read(profile.LoadingRva, 1)[0], start = read(profile.StartRva, 1)[0];
        if (loading != 0 || start > 1 ||
            !read(profile.ScriptSpaceRva, 3).SequenceEqual(new byte[] { 2, 0, 1 }) ||
            !read(profile.ScriptSpaceRva + 0x575C, 7).SequenceEqual(new byte[] { 0xA4, 3, 0x4D, 0x41, 0x49, 0x4E, 0 }))
            throw new InvalidDataException("Ожидание загруженной игры.");
        DetailedStatisticsSnapshot Capture()
        {
            var values = Fields.ToDictionary(f => f.SaveOffset, f => Read(f.Rva));
            for (int i = 0; i < 9; i++) values[0x2C + i * 4] = Read(0x504CE9C + i * 4);
            values[0x70] = Read(0x5039448); values[0x74] = Read(0x5039440);
            foreach (var (offset, rva) in Gta3DeCriminalRating.Inputs) values[offset] = Read(rva);
            int player = read(0x4FC306F, 1)[0];
            if (player > 1) throw new InvalidDataException("Неизвестный индекс игрока.");
            int? Stat(int offset) => values.TryGetValue(offset, out var value) ? value : null;
            int? Global(int offset) => Read(profile.ScriptSpaceRva + offset + 8);
            return new("Память игры · live · опрос 250 мс", true,
                Build(Stat, Global, Read(0x516E158 + player * 0x178)));
        }
        int Read(int rva) => I32(read(rva, 4), 0);
        var first = Capture(); var second = Capture();
        if (!first.Rows.SequenceEqual(second.Rows) || read(profile.LoadingRva, 1)[0] != loading || read(profile.StartRva, 1)[0] != start)
            throw new InvalidDataException("Счётчики изменились во время чтения; повторный опрос.");
        return second;
    }

    private static IReadOnlyList<DetailedStatistic> Build(Func<int, int?> stat, Func<int, int?> global, int? money)
    {
        var rows = new List<DetailedStatistic>
        {
            new("rank", "Очки криминального ранга", Gta3DeCriminalRating.Calculate(stat, money),
                "Расчёт по формуле GTA III DE; сверка с игровым меню ещё не завершена.")
        };
        foreach (var field in Fields) rows.Add(new(field.Id, field.Name, Counter(stat(field.SaveOffset))));
        var gangs = Enumerable.Range(0, 9).Select(i => Counter(stat(0x2C + i * 4))).ToArray();
        rows.Insert(2, new("gangs", "Убито членов банд", gangs.All(v => v.HasValue) ? gangs.Sum(v => (decimal)v!.Value) : null));
        rows.Add(new("money", "Сейчас долларов", money));
        foreach (var region in Regions)
            rows.Add(new(region.Id, region.Name, Counter(global(region.Offset)), "Накопительный итог острова; требуется контрольная live-проверка."));
        Session("police-session", "Полиция: преступников за текущую попытку", 1524, 5764);
        Session("fire-session", "Пожарный: пожаров за текущую попытку", 1516, 5584);
        Session("medic-current", "Медик: текущий уровень", 1508, 5256);
        rows.Add(new("medic-completed", "Медик: завершено уровней в текущей попытке", null,
            "Текущий уровень и завершённые уровни различаются; переход ещё не проверен."));
        int? made = Counter(stat(0x70)), total = Counter(stat(0x74));
        rows.Add(new("completion", "Пройдено игры", made.HasValue && total is > 0 ? Math.Min(100m, 100m * made.Value / total.Value) : null, Percent: true));
        rows.Add(new("weapon-kills", "Убийства по каждому оружию", null,
            "Источник пока не найден. Выстрелы, патроны и выбранное оружие не подменяют убийства."));
        return rows.AsReadOnly();

        void Session(string id, string name, int flag, int offset)
        {
            int? active = global(flag);
            if (active is not null and not 0 and not 1) throw new InvalidDataException("Неизвестный флаг задания.");
            rows.Add(new(id, name, active == 1 ? Counter(global(offset)) : null,
                active == 0 ? "Задание не активно." : "Скриптовый счётчик: границы попытки требуют live-проверки."));
        }
    }

    private static int? Counter(int? value)
    {
        if (value is < 0) throw new InvalidDataException("Отрицательный игровой счётчик.");
        return value;
    }
    private static int I32(byte[] data, int offset)
    {
        if (offset < 0 || offset > data.Length - 4) throw new InvalidDataException("Поле статистики вне границ данных.");
        return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
    }
}
