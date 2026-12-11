using System.Buffers.Binary;

namespace GameStatsTracker.Maps.Core;

/// <summary>Bound dimensions BEFORE invoking a native image decoder. PNG/JPEG/WebP only.</summary>
public static class ImageAsset
{
    public static (int Width, int Height) Validate(byte[] data)
    {
        if (data.Length is < 16 or > MapPackage.MaxAssetBytes) throw new InvalidDataException("Недопустимый размер изображения.");
        var (w, h) = Dimensions(data);
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384 || (long)w * h > 40_000_000)
            throw new InvalidDataException("Изображение: максимум 16384 по стороне и 40 млн пикселей. Используйте меньший размер.");
        return (w, h);
    }

    private static (int, int) Dimensions(byte[] b)
    {
        if (b.Length >= 24 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            b.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            return (BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20)));
        if (b[0] == 0xFF && b[1] == 0xD8)
        {
            int p = 2;
            while (p + 4 < b.Length)
            {
                if (b[p++] != 0xFF) break;
                while (p < b.Length && b[p] == 0xFF) p++;
                if (p >= b.Length) break;
                int marker = b[p++];
                if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) continue;
                if (marker is 0xDA or 0xD9 || p > b.Length - 2) break;
                int size = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p));
                if (size < 2 || size > b.Length - p) break;
                if (marker is 0xC0 or 0xC1 or 0xC2 && size >= 7)
                    return (BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p + 5)), BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p + 3)));
                p += size;
            }
        }
        if (b.Length >= 30 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WEBP"u8))
        {
            if (b.AsSpan(12, 4).SequenceEqual("VP8X"u8))
            {
                if ((b[20] & 2) != 0) throw new InvalidDataException("Анимированные изображения не поддерживаются.");
                return (1 + b[24] + (b[25] << 8) + (b[26] << 16), 1 + b[27] + (b[28] << 8) + (b[29] << 16));
            }
            if (b.AsSpan(12, 4).SequenceEqual("VP8 "u8) && b.AsSpan(23, 3).SequenceEqual(new byte[] { 0x9D, 0x01, 0x2A }))
                return (BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(26)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(28)) & 0x3FFF);
            if (b.AsSpan(12, 4).SequenceEqual("VP8L"u8) && b[20] == 0x2F)
                return (1 + b[21] + ((b[22] & 0x3F) << 8), 1 + (b[22] >> 6) + (b[23] << 2) + ((b[24] & 15) << 10));
        }
        throw new InvalidDataException("Ожидается статическое изображение PNG, JPEG или WebP.");
    }
}
