using System.Buffers.Binary;
using System.Text;

namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockSaveMetadata(string Caption, string LevelId, string LevelTitle);

/// <summary>Reads only the fixed RGMH metadata header. Does not infer progress from serialized strings.</summary>
public static class BioShockSaveReader
{
    public const int HeaderSize = 8232;
    private const int CaptionOffset = 2088;

    public static BioShockSaveMetadata Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || !data[..4].SequenceEqual("RGMH"u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(data[4..]) != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(data[8..]) != HeaderSize ||
            ReadString(data.Slice(40, 2048)) != "Bioshock")
            throw new InvalidDataException("Неизвестный или неполный заголовок сохранения BioShock (.bsb).");
        string caption = ReadString(data.Slice(CaptionOffset, 2048));
        int separator = caption.IndexOf(" - ", StringComparison.Ordinal);
        string level = separator > 0 ? caption[..separator] : "";
        if (string.IsNullOrWhiteSpace(level))
            throw new InvalidDataException("В заголовке сохранения не найден идентификатор уровня.");
        return new(caption, level, LevelTitle(level));
    }

    private static string ReadString(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i += 2)
            if (data[i] == 0 && data[i + 1] == 0) return Encoding.Unicode.GetString(data[..i]);
        throw new InvalidDataException("Строка заголовка не завершена.");
    }

    public static string LevelTitle(string id) => id.ToLowerInvariant() switch
    {
        "1-welcome" => "Добро пожаловать в Восторг",
        "1-medical" => "Медицинский павильон",
        "2-fisheries" => "Дары Нептуна",
        _ => id
    };

    public static BioShockSaveMetadata ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] header = new byte[HeaderSize];
        try { stream.ReadExactly(header); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("Сохранение ещё не записано полностью.", ex); }
        return Read(header);
    }
}
