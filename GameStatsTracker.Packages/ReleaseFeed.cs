using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStatsTracker.Packages;

internal sealed class ReleaseFeed(string? source, HttpClient http)
{
    private const string PrivatePrefix = "github-private:";
    private Dictionary<string, long>? _assets;
    public bool Configured => !string.IsNullOrWhiteSpace(source);
    public bool IsLocal => Configured && Path.IsPathFullyQualified(source!);
    public bool IsPrivate => source?.StartsWith(PrivatePrefix, StringComparison.Ordinal) == true;

    public async Task Download(string file, Stream target, long limit, CancellationToken token, IProgress<int>? progress = null)
    {
        if (!Configured) throw new InvalidOperationException("Укажите адрес каталога в feed.txt.");
        if (IsPrivate)
        {
            string repo = source![PrivatePrefix.Length..];
            if (!Regex.IsMatch(repo, @"\A[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*\z"))
                throw new InvalidDataException("Некорректный адрес закрытого репозитория.");
            // Pin asset IDs for this refresh, even if a new release appears during installation.
            if (file == "catalog.json" || _assets is null)
            {
                using var list = new MemoryStream();
                await GitHub($"repos/{repo}/releases?per_page=30", false, list, 4194304, token, null);
                _assets = SelectBeta(list.ToArray());
            }
            if (!_assets.TryGetValue(file, out long id))
                throw new InvalidDataException($"В закрытом выпуске нет {file}. Обновите каталог.");
            await GitHub($"repos/{repo}/releases/assets/{id}", true, target, limit, token, progress);
            return;
        }
        using var response = IsLocal ? null : await http.GetAsync(
            source!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? new Uri(source.TrimEnd('/') + "/" + file)
            : throw new InvalidDataException("Для каталога нужен HTTPS или локальная папка."), HttpCompletionOption.ResponseHeadersRead, token);
        await using Stream stream = response is null ? File.OpenRead(Path.Combine(source!, file)) :
            await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync(token);
        await Copy(stream, target, limit, token, progress);
    }

    internal static Dictionary<string, long> SelectBeta(byte[] json)
    {
        using var list = JsonDocument.Parse(json);
        var beta = list.RootElement.EnumerateArray().Where(r => !r.GetProperty("draft").GetBoolean() &&
            r.GetProperty("prerelease").GetBoolean() && r.GetProperty("tag_name").GetString()!.StartsWith("gst-beta-", StringComparison.Ordinal))
            .OrderByDescending(r => r.GetProperty("published_at").GetDateTimeOffset()).ThenByDescending(r => r.GetProperty("id").GetInt64())
            .FirstOrDefault();
        if (beta.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("На GitHub ещё нет опубликованной беты с тегом gst-beta-…");
        return beta.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!, a => a.GetProperty("id").GetInt64());
    }

    // Only the private preview uses GitHub CLI. It handles authentication and redirects itself.
    private static async Task GitHub(string apiPath, bool binary, Stream target, long limit, CancellationToken token, IProgress<int>? progress)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] locations = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI", "gh.exe"),
            Path.Combine(local, "Programs", "GitHub CLI", "gh.exe"), Path.Combine(local, "Microsoft", "WinGet", "Links", "gh.exe")];
        var cli = locations.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException(
            "Для закрытой беты установите GitHub CLI и выполните gh auth login. Затем обновите каталог.");
        var start = new ProcessStartInfo(cli)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "api", "--hostname", "github.com", apiPath },
            Environment = { ["GH_PROMPT_DISABLED"] = "1", ["GH_NO_UPDATE_NOTIFIER"] = "1" }
        };
        if (binary) { start.ArgumentList.Add("-H"); start.ArgumentList.Add("Accept: application/octet-stream"); }
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить GitHub CLI.");
        try
        {
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            await Copy(process.StandardOutput.BaseStream, target, limit, token, progress);
            await process.WaitForExitAsync(token);
            await errors;
            if (process.ExitCode != 0) throw new IOException("GitHub недоступен. Проверьте сеть, gh auth status и доступ к закрытому репозиторию.");
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }

    private static async Task Copy(Stream stream, Stream target, long limit, CancellationToken token, IProgress<int>? progress)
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
