using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>
/// Reads hidden-package progress from a GTA III Definitive Edition save.
/// </summary>
/// <remarks>
/// GTA III creates packages with SCM opcode 02EC. The save does not contain a
/// permanent id for such a pickup: collected packages are removed from the
/// PICKUPS block. Therefore the stable identity used here is the package's
/// ordinal in the original script and its world coordinates.
/// </remarks>
public sealed class Gta3DeHiddenPackageService
{
    private const int HeaderLastMissionLengthOffset = 0x24;
    private const int HeaderLastMissionOffset = 0x28;
    private const int SimpleVariablesLength = 118;
    private const int PickupBlockIndex = 6;
    private const int PlayerInfoBlockIndex = 15;
    private const int PickupRecordSize = 28;
    private const int PickupCount = 336;
    private const int HiddenPackageType = 5;
    private const ushort HiddenPackageModel = 1321; // package1.dff

    private readonly SaveFileReader _reader;
    private readonly Action<string>? _log;

    public Gta3DeHiddenPackageService(
        SaveFileReader reader,
        Action<string>? log = null)
    {
        _reader = reader;
        _log = log;
    }

    public Gta3DeHiddenPackageSnapshot ReadSnapshot(string path)
    {
        string fullPath = Path.GetFullPath(path);

        try
        {
            byte[] data = _reader.Read(path);
            return Parse(data, fullPath, File.GetLastWriteTimeUtc(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"Ошибка чтения спрятанных пакетов: {ex.Message}");
            return new Gta3DeHiddenPackageSnapshot(
                fullPath,
                File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue,
                0,
                0,
                100,
                Array.Empty<HiddenPackageProgress>(),
                "Не определено",
                ex.Message);
        }
    }

    /// <summary>Parses an already stable, read-only copy of the save.</summary>
    public Gta3DeHiddenPackageSnapshot Parse(
        byte[] data, string fullPath, DateTime lastWriteTimeUtc)
    {
        (int collected, int total, HashSet<(float X, float Y, float Z)> present) =
            ReadSaveState(data);

        var packages = new List<HiddenPackageProgress>(PackageLocations.Length);
        foreach ((float x, float y, float z) in PackageLocations)
        {
            bool isCollected = !present.Any(p =>
                Math.Abs(p.X - x) < 0.01f &&
                Math.Abs(p.Y - y) < 0.01f &&
                Math.Abs(p.Z - z) < 0.01f);

            packages.Add(new HiddenPackageProgress(
                packages.Count + 1,
                x,
                y,
                z,
                isCollected));
        }

        int detectedCollected = packages.Count(p => p.IsCollected);
        string source =
            $"PlayerInfo: {collected}/{total}; PICKUPS: " +
            $"{present.Count} оставшихся пакетов";

        if (collected != detectedCollected)
        {
            throw new InvalidDataException(
                $"Неизвестные координаты пакетов: счётчик {collected}, " +
                $"по каталогу {detectedCollected}. Статусы не применены.");
        }

        Log($"Спрятанные пакеты: собрано {detectedCollected}/{total}.");

        return new Gta3DeHiddenPackageSnapshot(
            fullPath,
            lastWriteTimeUtc,
            data.Length,
            detectedCollected,
            total,
            packages.AsReadOnly(),
            source,
            null);
    }

    private static (int Collected, int Total, HashSet<(float X, float Y, float Z)> Present)
        ReadSaveState(byte[] data)
    {
        if (ReadInt32(data, 0) != unchecked((int)0xFF00FF00) ||
            ReadInt32(data, 4) != 16 || ReadInt32(data, 0x18) != 16)
        {
            throw new InvalidDataException("Поддерживаются сохранения GTA III DE ревизии 16.");
        }

        int headerLength = ReadInt32(data, HeaderLastMissionLengthOffset);
        if (headerLength is < 1 or > 64 ||
            HeaderLastMissionOffset + headerLength > data.Length ||
            data[HeaderLastMissionOffset + headerLength - 1] != 0)
        {
            throw new InvalidDataException("Некорректный заголовок GTA III DE.");
        }

        int metadataLengthOffset = HeaderLastMissionOffset + headerLength + SimpleVariablesLength;
        int metadataLength = ReadInt32(data, metadataLengthOffset);
        if (metadataLength <= 0 || metadataLength > data.Length - metadataLengthOffset - 12)
        {
            throw new InvalidDataException("Некорректная длина METADATA.");
        }
        int scriptsOffset = metadataLengthOffset + 4 + metadataLength;
        if (!IsTag(data, scriptsOffset, "SCR"))
        {
            throw new InvalidDataException("Не найден блок SCR сохранения.");
        }

        int scriptsLength = ReadInt32(data, scriptsOffset + 4);
        if (scriptsLength < 0 || scriptsLength > data.Length - scriptsOffset - 8)
        {
            throw new InvalidDataException("Некорректная длина SCR.");
        }
        int cursor = scriptsOffset + 8 + scriptsLength;
        byte[]? pickups = null;
        byte[]? playerInfo = null;

        for (int index = 0; index < 19; index++)
        {
            int size = ReadInt32(data, cursor);
            int payloadOffset = cursor + 4;

            if (size < 0 || payloadOffset > data.Length - size)
            {
                throw new InvalidDataException("Повреждена цепочка блоков сохранения.");
            }

            string? tag = index switch
            {
                8 => "RST", 9 => "RDR", 10 => "ZNS", 11 => "GNG",
                12 => "CGN", 14 => "AUD", 18 => "PTP", _ => null
            };
            if (tag is not null && (size < 8 || !IsTag(data, payloadOffset, tag)))
            {
                throw new InvalidDataException($"Нарушен порядок блоков: ожидался {tag}.");
            }

            if (index == PickupBlockIndex)
            {
                pickups = data.AsSpan(payloadOffset, size).ToArray();
            }
            else if (index == PlayerInfoBlockIndex)
            {
                playerInfo = data.AsSpan(payloadOffset, size).ToArray();
            }

            cursor = payloadOffset + size;
        }

        if (pickups is null || playerInfo is null ||
            pickups.Length != PickupRecordSize * PickupCount + 84 ||
            playerInfo.Length < 0x1B)
        {
            throw new InvalidDataException("В сохранении отсутствуют нужные блоки.");
        }

        var present = new HashSet<(float X, float Y, float Z)>();
        for (int index = 0; index < PickupCount; index++)
        {
            int offset = index * PickupRecordSize;
            byte type = pickups[offset];
            ushort model = BinaryPrimitives.ReadUInt16LittleEndian(
                pickups.AsSpan(offset + 12, sizeof(ushort)));

            if (type != HiddenPackageType || model != HiddenPackageModel)
            {
                continue;
            }

            float x = BinaryPrimitives.ReadSingleLittleEndian(pickups.AsSpan(offset + 16));
            float y = BinaryPrimitives.ReadSingleLittleEndian(pickups.AsSpan(offset + 20));
            float z = BinaryPrimitives.ReadSingleLittleEndian(pickups.AsSpan(offset + 24));
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) ||
                !present.Add((x, y, z)))
            {
                throw new InvalidDataException("Повреждены координаты пакетов.");
            }
        }

        int collected = ReadInt32(playerInfo, 0x13);
        int total = ReadInt32(playerInfo, 0x17);
        if (total != PackageLocations.Length || collected < 0 || collected > total ||
            present.Count != total - collected)
        {
            throw new InvalidDataException(
                "Счётчик PlayerInfo не согласован с PICKUPS или сохранение модифицировано.");
        }

        return (collected, total, present);
    }

    private static int ReadInt32(byte[] data, int offset)
    {
        if (offset < 0 || offset > data.Length - sizeof(int))
        {
            throw new InvalidDataException("Выход за границы сохранения.");
        }

        return BinaryPrimitives.ReadInt32LittleEndian(
            data.AsSpan(offset, sizeof(int)));
    }

    private static bool IsTag(byte[] data, int offset, string tag)
    {
        return offset >= 0 && offset <= data.Length - 4 &&
            data[offset] == tag[0] &&
            data[offset + 1] == tag[1] &&
            data[offset + 2] == tag[2] &&
            data[offset + 3] == 0;
    }

    private void Log(string message) => _log?.Invoke(message);

    // main.scm order; exact DE positions extracted from samples/E_other_money.sav
    // (0/100, all packages present). In particular #4 has a different Z than
    // the commonly published classic-game script (16.6875 instead of 16).
    private static readonly (float X, float Y, float Z)[] PackageLocations =
    [
        new(1105.25f, -1020f, 25.0625f), new(877.5625f, -788f, 27.5625f), new(1254f, -611.1875f, 22.75f),
        new(1045.75f, -967.0625f, 16.6875f), new(942.0625f, -793.375f, 14.875f), new(934f, -718.875f, 14.75f),
        new(898.0625f, -414.6875f, 26.5f), new(846.875f, -442.5f, 23.1875f), new(927.0625f, -404.375f, 29.0625f),
        new(864.25f, -171.5f, 3.5f), new(1538.25f, -174.375f, 19.1875f), new(1213.0625f, -127.0625f, 15.0625f),
        new(753.5625f, 137f, 3.5f), new(1162f, -101.75f, 12f), new(1155.5625f, -191.5f, 14.375f),
        new(1285.5f, -247.5f, 42.375f), new(1007.1875f, -219.5625f, 6.6875f), new(1138.1875f, -250f, 24.25f),
        new(1023.5625f, -423.6875f, 14.875f), new(1237.5f, -854.0625f, 20.5625f), new(1478.25f, -1150.6875f, 12f),
        new(1018.875f, -56.75f, 21f), new(1465.6875f, -166.5f, 55.5f), new(1120.1875f, -926.1875f, 16f),
        new(1206.5f, -821.5f, 15f), new(940.1875f, -199.875f, 5f), new(979.25f, -1143.0625f, 13.0625f),
        new(1195.5f, -908.75f, 14.875f), new(1470.375f, -811.375f, 22.375f), new(1320.5f, -365.5f, 15.1875f),
        new(932.5625f, -477.25f, -10.75f), new(1305.875f, -380.875f, 39.5f), new(938.1875f, -1258.25f, 3.5f),
        new(36.75f, -530.1875f, 26f), new(414.375f, -279.25f, 23.5625f), new(203.5f, -1252.5625f, 59.25f),
        new(77.6875f, -352.25f, 16.0625f), new(120.875f, 243.6875f, 11.375f), new(49.375f, 36.25f, 16.6875f),
        new(68.0625f, -773.25f, 22.75f), new(-4f, -1129.0625f, 26f), new(-134.6875f, -1386.875f, 26.1875f),
        new(-23.5f, -1472.375f, 19.6875f), new(112.0625f, -1227.5625f, 26f), new(218.25f, -1237.75f, 20.375f),
        new(308f, -1533.375f, 23.5625f), new(468.5625f, -1457.1875f, 44.25f), new(355.0625f, -1085.6875f, 25.875f),
        new(312.375f, -483.75f, 29f), new(322.25f, -447.0625f, 23.375f), new(586.6875f, -795f, 1.5625f),
        new(504.25f, -1027.75f, 1.6875f), new(174.0625f, -1259.5f, 32.0625f), new(248.75f, -958.25f, 26f),
        new(54.75f, -566.5f, 26.0625f), new(-77f, -1490.0625f, 26f), new(556f, -231.375f, 22.75f),
        new(-38.1875f, -1434.25f, 31.75f), new(194.75f, -0.5f, 19.75f), new(223.0625f, -272.1875f, 16.0625f),
        new(-18.0625f, -222.25f, 29.75f), new(-69.25f, -469.1875f, 16.0625f), new(-270.6875f, -631.5625f, 72.25f),
        new(-59.1875f, -579.75f, 15.875f), new(392.75f, -1135.5625f, 15.875f), new(145f, -1584f, 30.6875f),
        new(428.0625f, -340.375f, 16.1875f), new(351.0625f, -980.5f, 33.0625f), new(-221.75f, -1487.5625f, 5.75f),
        new(-1193.0625f, -75.75f, 47.375f), new(-1090.5f, 131.6875f, 58.6875f), new(-1015.5f, -13f, 49.0625f),
        new(-821.75f, -184.875f, 33.75f), new(-849.0625f, -209.375f, 41.75f), new(-736.375f, 304.6875f, 54.0625f),
        new(-678.0625f, 308.5625f, 59.75f), new(-609.1875f, 286.6875f, 65.0625f), new(-329.5625f, 320.0625f, 60.6875f),
        new(-1221.0625f, 562.75f, 68.5625f), new(-1131.875f, 605.375f, 68.5625f), new(-1098.375f, 471.25f, 35.5f),
        new(-1208.0625f, 325.1875f, 3.375f), new(-1216.1875f, 347.875f, 30.375f), new(-1211.875f, -166.875f, 58.6875f),
        new(-1195.1875f, -7.6875f, 59.75f), new(-206.875f, 328.75f, 3.375f), new(-753.1875f, 142f, 10.0625f),
        new(-697.875f, -182.0625f, 9.1875f), new(-748.375f, -807f, -13.5625f), new(-489.875f, -44.875f, 3.75f),
        new(-632.875f, 67.5625f, 18.75f), new(-546.75f, 10.6875f, 3.875f), new(-1032.5625f, -573.375f, 10.875f),
        new(-542f, -1046.5625f, 3.375f), new(-1556.375f, -905.75f, 14.5f), new(-1327f, -624.6875f, 11.0625f),
        new(-737.375f, -745.375f, 9.6875f), new(-1278.6875f, -776f, 11.0625f), new(-1494.6875f, -1097.25f, 3.375f),
        new(-837.75f, -469.1875f, 10.75f)
    ];
}
