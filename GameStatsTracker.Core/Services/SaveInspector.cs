using System.Security.Cryptography;
using System.Text;
using GameStatsTracker.Core.Models;

namespace GameStatsTracker.Core.Services;

public sealed class SaveInspector
{
    private readonly SaveFileReader _reader;

    public SaveInspector(SaveFileReader reader)
    {
        _reader = reader;
    }

    public SaveFileInfo Inspect(string path)
    {
        byte[] data = _reader.Read(path);

        string hash = Convert.ToHexString(
            SHA256.HashData(data));

        string header = BuildHexPreview(data, 256);

        return new SaveFileInfo(
            FullPath: Path.GetFullPath(path),
            SizeBytes: data.Length,
            Sha256: hash,
            HeaderHex: header);
    }

    private static string BuildHexPreview(
        byte[] data,
        int maxBytes)
    {
        var result = new StringBuilder();

        int count = Math.Min(data.Length, maxBytes);

        for (int offset = 0; offset < count; offset += 16)
        {
            int length = Math.Min(16, count - offset);

            string hex = BitConverter.ToString(
                    data,
                    offset,
                    length)
                .Replace("-", " ");

            result.AppendLine(
                $"0x{offset:X8}: {hex}");
        }

        return result.ToString();
    }
}
