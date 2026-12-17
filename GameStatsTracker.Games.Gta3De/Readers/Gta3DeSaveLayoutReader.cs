using System.Buffers.Binary;

namespace GameStatsTracker.Games.Gta3De.Readers;

internal readonly record struct SaveBlockRange(int DataOffset, int DataLength);

internal sealed record Gta3DeSaveLayout(SaveBlockRange Pickups, SaveBlockRange PlayerInfo)
{
    public SaveBlockRange Metadata { get; init; }
    public SaveBlockRange Scripts { get; init; }
    public SaveBlockRange Stats { get; init; }
}

/// <summary>
/// Walks the revision-16 DE block chain. Absolute offsets and distances from EOF
/// are not stable: preceding blocks and the trailing DE data can change size.
/// Shared by all production save readers, including the CLI file monitor.
/// </summary>
internal static class Gta3DeSaveLayoutReader
{
    public static Gta3DeSaveLayout Read(byte[] data)
    {
        if (ReadInt32(data, 0) != unchecked((int)0xFF00FF00) ||
            ReadInt32(data, 4) != 16 || ReadInt32(data, 0x18) != 16)
        {
            throw new InvalidDataException("Поддерживаются сохранения GTA III DE ревизии 16.");
        }

        int keyLength = ReadInt32(data, 0x24);
        if (keyLength is < 1 or > 64 || 0x28 + keyLength > data.Length ||
            data[0x28 + keyLength - 1] != 0)
        {
            throw new InvalidDataException("Некорректный заголовок GTA III DE.");
        }

        int metadataLengthOffset = 0x28 + keyLength + 118;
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
        SaveBlockRange pickups = default, playerInfo = default, stats = default;
        for (int index = 0; index < 19; index++)
        {
            int size = ReadInt32(data, cursor);
            int payloadOffset = cursor + 4;
            if (size < 0 || size > data.Length - payloadOffset)
            {
                throw new InvalidDataException("Повреждена цепочка блоков сохранения.");
            }

            string? tag = index switch
            {
                8 => "RST", 9 => "RDR", 10 => "ZNS", 11 => "GNG",
                12 => "CGN", 14 => "AUD", 18 => "PTP", _ => null
            };
            if (tag is not null)
            {
                if (size < 8 || !IsTag(data, payloadOffset, tag))
                    throw new InvalidDataException($"Нарушен порядок блоков: ожидался {tag}.");

                int innerSize = ReadInt32(data, payloadOffset + 4);
                if (innerSize < 0 || innerSize > size - 8)
                    throw new InvalidDataException($"Некорректная внутренняя длина {tag}.");
            }

            if (index == 6) pickups = new SaveBlockRange(payloadOffset, size);
            if (index == 15) playerInfo = new SaveBlockRange(payloadOffset, size);
            if (index == 16) stats = new SaveBlockRange(payloadOffset, size);
            cursor = payloadOffset + size;
        }

        if (playerInfo.DataLength < 0x1B)
            throw new InvalidDataException("Блок PlayerInfo слишком короткий.");

        return new Gta3DeSaveLayout(pickups, playerInfo)
        {
            Metadata = new(metadataLengthOffset + 4, metadataLength),
            Scripts = new(scriptsOffset + 8, scriptsLength),
            Stats = stats
        };
    }

    private static int ReadInt32(byte[] data, int offset)
    {
        if (offset < 0 || offset > data.Length - sizeof(int))
            throw new InvalidDataException("Выход за границы сохранения.");

        return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, sizeof(int)));
    }

    private static bool IsTag(byte[] data, int offset, string tag) =>
        offset >= 0 && offset <= data.Length - 4 &&
        data[offset] == tag[0] && data[offset + 1] == tag[1] &&
        data[offset + 2] == tag[2] && data[offset + 3] == 0;
}
