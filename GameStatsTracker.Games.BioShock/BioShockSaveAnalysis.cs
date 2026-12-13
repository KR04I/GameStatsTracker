using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockSaveAnalysis(BioShockSaveMetadata Metadata, int CandidateBlocks,
    int DecodedBytes, IReadOnlyList<string> References)
{
    public override string ToString() => $"{Metadata.Caption}\nКандидаты сжатых блоков: {CandidateBlocks}\n" +
        $"Распаковано: {DecodedBytes:N0} байт\nНайденные ссылки:\n{string.Join("\n", References)}\n\n" +
        "Ссылки встречаются и до получения предмета/активации цели. Это НЕ список собранного или выполненного. " +
        "Структура журнала ещё не подтверждена; статусы неизвестны. Источник — сохранение, не live.";
}

/// <summary>Bounded diagnostic discovery, not a gameplay-state parser.</summary>
public static class BioShockSaveAnalyzer
{
    public const int MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxBlockBytes = 32768;
    private const int MaxDecodedBytes = 64 * 1024 * 1024;
    private static readonly string[] KnownReferences =
        ["Med_Cf_WishUWereHere", "Med_Sb_BathroomWall", "QuestManager", "TopLevelQuests", "ItemInventory", "GoToMedical", "Head to Medical!"];

    public static BioShockSaveAnalysis ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxFileBytes) throw new InvalidDataException("Сохранение превышает диагностический лимит 64 МиБ.");
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return Analyze(bytes);
    }

    public static BioShockSaveAnalysis Analyze(byte[] bytes)
    {
        if (bytes.Length > MaxFileBytes) throw new InvalidDataException("Слишком большое сохранение.");
        var metadata = BioShockSaveReader.Read(bytes);
        int start = EndOfPreview(bytes);
        int blocks = 0, total = 0;
        var references = new HashSet<string>(StringComparer.Ordinal);
        // A four-byte length followed by a complete zlib member. Unknown inter-block
        // records remain opaque. Discovery deliberately never interprets references as flags.
        byte[] decoded = new byte[MaxBlockBytes + 1];
        int attempts = 0;
        for (int offset = start; offset <= bytes.Length - 10; offset++)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
            if (length is < 6 or > 1024 * 1024 || length > bytes.Length - offset - 4) continue;
            int member = offset + 4;
            if (bytes[member] != 0x78 || ((bytes[member] << 8) + bytes[member + 1]) % 31 != 0 ||
                (bytes[member + 1] & 0x20) != 0) continue;
            if (++attempts > 4096) throw new InvalidDataException("Превышен лимит кандидатов сжатых блоков.");
            try
            {
                using var input = new MemoryStream(bytes, member, length, false);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                int count = 0, read;
                while (count < decoded.Length && (read = zlib.Read(decoded, count, decoded.Length - count)) > 0) count += read;
                if (count is 0 or > MaxBlockBytes) continue;
                // Verify the advertised trailer too: truncated members must not become evidence.
                uint a = 1, b = 0;
                for (int i = 0; i < count; i++) { a = (a + decoded[i]) % 65521; b = (b + a) % 65521; }
                if (((b << 16) | a) != BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(member + length - 4))) continue;
                total = checked(total + count);
                if (total > MaxDecodedBytes) throw new IOException("Превышен лимит распакованных данных.");
                blocks++;
                foreach (string reference in KnownReferences)
                {
                    if (decoded.AsSpan(0, count).IndexOf(Encoding.Unicode.GetBytes(reference)) >= 0 ||
                        decoded.AsSpan(0, count).IndexOf(Encoding.ASCII.GetBytes(reference)) >= 0) references.Add(reference);
                }
                offset += 3 + length;
            }
            catch (InvalidDataException) { /* Not a complete supported candidate. */ }
        }
        return new(metadata, blocks, total, KnownReferences.Where(references.Contains).ToArray());
    }

    private static int EndOfPreview(byte[] bytes)
    {
        int offset = BioShockSaveReader.HeaderSize;
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (bytes.Length - offset < 8 || !bytes.AsSpan(offset, 8).SequenceEqual(signature))
            throw new InvalidDataException("Не найдено PNG-превью сохранения.");
        offset += 8;
        while (bytes.Length - offset >= 12)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset));
            if (length > bytes.Length - offset - 12) break;
            bool end = bytes.AsSpan(offset + 4, 4).SequenceEqual("IEND"u8);
            offset += checked((int)length + 12);
            if (end && length == 0) return offset;
        }
        throw new InvalidDataException("Повреждено PNG-превью сохранения.");
    }
}
