using System.Security.Cryptography;
using System.Text;

namespace GameStatsTracker.Core.Steam;

public sealed class SteamImageCache(HttpClient http, string directory)
{
    public async Task<byte[]?> GetAsync(string url, CancellationToken token = default)
    {
        var uri = SteamImageUrl.ToHttps(url);
        if (uri is null) return null;
        string path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri))) + ".image");
        try
        {
            if (File.Exists(path))
            {
                byte[] cached = await File.ReadAllBytesAsync(path, token);
                if (IsImage(cached)) return cached;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(token);
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (bytes.Length + read > 2_000_000) throw new InvalidDataException("Слишком большая иконка Steam.");
            bytes.Write(buffer, 0, read);
        }
        byte[] data = bytes.ToArray();
        if (!IsImage(data)) throw new InvalidDataException("Steam вернул не изображение.");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(path, data, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return data;
    }

    private static bool IsImage(byte[] data) => data.Length >= 8 &&
        ((data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4e && data[3] == 0x47) ||
         (data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff));
}
