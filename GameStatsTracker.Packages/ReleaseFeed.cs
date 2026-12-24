namespace GameStatsTracker.Packages;

internal sealed class ReleaseFeed(string? source, HttpClient http)
{
    public bool Configured => !string.IsNullOrWhiteSpace(source);
    public bool IsLocal => Configured && Path.IsPathFullyQualified(source!);
    internal GitHubReleases? GitHub { get; set; }

    public async Task Download(string file, Stream target, long limit, CancellationToken token, IProgress<int>? progress = null,
        string? installerVersion = null)
    {
        if (!Configured) throw new InvalidOperationException("Укажите адрес каталога в feed.txt.");
        if (!IsLocal && !source!.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Для каталога нужен HTTPS или локальная папка.");
        using var response = IsLocal ? null : GitHub is not null ? await GitHub.OpenAsync(file, installerVersion, token) : await http.GetAsync(
            new Uri(source!.TrimEnd('/') + "/" + file), HttpCompletionOption.ResponseHeadersRead, token);
        if (response?.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidDataException("Файл выпуска недоступен. Обновите каталог или обратитесь к издателю.");
        await using Stream stream = response is null ? File.OpenRead(Path.Combine(source!, file)) :
            await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync(token);
        await Copy(stream, target, limit, token, progress);
    }

    internal static async Task Copy(Stream stream, Stream target, long limit, CancellationToken token, IProgress<int>? progress = null)
    {
        var buffer = new byte[81920];
        long received = 0;
        int previous = -1;
        int n;
        while ((n = await stream.ReadAsync(buffer, token)) > 0)
        {
            received += n;
            if (received > limit) throw new InvalidDataException("Превышен размер загрузки.");
            await target.WriteAsync(buffer.AsMemory(0, n), token);
            int percent = (int)(100 * received / limit);
            if (percent != previous) progress?.Report(previous = percent);
        }
    }
}
