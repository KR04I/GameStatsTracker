using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStatsTracker.Packages;

public sealed class GitHubAccessException(string message) : IOException(message);

// The catalog and its assets belong to one published pre-release. Desktop installers live under v<version>.
internal sealed class GitHubReleases
{
    private readonly HttpClient _http;
    private readonly bool _beta;
    private readonly string _prefix;
    private readonly string _api;
    private string? _access;
    private Catalog? _current;
    private sealed record Catalog(string Tag, DateTimeOffset Published, long Id, Dictionary<string, long> Assets);
    public string Repository { get; }

    private GitHubReleases(string repository, PackageChannel channel, HttpClient http)
    {
        Repository = repository;
        _http = http;
        _api = $"https://api.github.com/repos/{repository}/releases";
        _beta = channel == PackageChannel.ClosedBeta;
        _prefix = _beta ? "gst-feed-beta-" : "gst-feed-stable-";
    }

    public static GitHubReleases? Create(string? source, PackageChannel channel, HttpClient http)
    {
        var match = Regex.Match(source ?? "", @"\Ahttps://api\.github\.com/repos/([a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*)/releases/?\z");
        return match.Success ? new(match.Groups[1].Value, channel, http) : null;
    }

    public void SetAccess(string? token)
    {
        if (token is not null && (!_beta || !Regex.IsMatch(token, @"\Agithub_pat_[A-Za-z0-9_]+\z")))
            throw new ArgumentException("Для закрытого репозитория нужен Fine-grained personal access token с правом Contents: Read-only.");
        _access = token;
        _current = null;
    }

    private async Task<HttpResponseMessage> ApiAsync(string suffix, bool binary, CancellationToken token)
    {
        // Never set DefaultRequestHeaders.Authorization: the shared client also downloads public resources.
        using var request = new HttpRequestMessage(HttpMethod.Get, _api + suffix);
        request.Headers.UserAgent.ParseAdd("GameStatsTracker/1.0");
        request.Headers.Accept.Add(new(binary ? "application/octet-stream" : "application/vnd.github+json"));
        if (_access is { } access) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden &&
                response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) && values.Contains("0"))
                throw new IOException("GitHub временно ограничил число запросов. Повторите проверку позже.");
            // Anonymous access to a private repository returns 404. A missing asset, rate limit or
            // outage must not prompt public users to create a personal token.
            if (_beta && ((response.StatusCode == HttpStatusCode.NotFound && suffix.StartsWith('?')) ||
                (request.Headers.Authorization is not null && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)))
                throw new GitHubAccessException($"GitHub не открыл {Repository}. Если это приватная бета, предоставьте доступ на время сеанса.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidDataException("Файл или тег выпуска отсутствует на GitHub. Проверьте публикацию и обновите каталог.");
            throw new IOException($"Не удалось получить выпуск GitHub (HTTP {(int)response.StatusCode}).");
        }
    }

    private async Task<JsonDocument> JsonAsync(string suffix, CancellationToken token)
    {
        using var response = await ApiAsync(suffix, false, token);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var body = new MemoryStream();
        await ReleaseFeed.Copy(stream, body, 8 * 1024 * 1024, token);
        return JsonDocument.Parse(body.ToArray());
    }

    private static Dictionary<string, long> Assets(JsonElement release) => release.GetProperty("assets").EnumerateArray()
        .Where(a => a.GetProperty("state").GetString() == "uploaded")
        .ToDictionary(a => a.GetProperty("name").GetString()!, a => a.GetProperty("id").GetInt64(), StringComparer.Ordinal);

    private async Task<Catalog> FindCatalog(CancellationToken token)
    {
        for (int page = 1; page <= 5; page++)
        {
            using var list = await JsonAsync($"?per_page=30&page={page}", token);
            var candidates = new List<Catalog>();
            foreach (var release in list.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean() || !release.GetProperty("prerelease").GetBoolean()) continue;
                var tag = release.GetProperty("tag_name").GetString()!;
                if (!tag.StartsWith(_prefix, StringComparison.Ordinal) || !Regex.IsMatch(tag[_prefix.Length..], @"\A[0-9]+\z")) continue;
                candidates.Add(new(tag, release.GetProperty("published_at").GetDateTimeOffset(), release.GetProperty("id").GetInt64(), Assets(release)));
            }
            if (candidates.Count != 0) return candidates.OrderByDescending(c => c.Published).ThenByDescending(c => c.Id).First();
            if (list.RootElement.GetArrayLength() < 30) break;
        }
        throw new InvalidDataException($"Нет опубликованного каталога {_prefix}… в {Repository}. Убедитесь, что отмечен Pre-release.");
    }

    public async Task<HttpResponseMessage> OpenAsync(string file, string? installerVersion, CancellationToken token)
    {
        string tag;
        long id = 0;
        if (installerVersion is null)
        {
            var current = _current;
            if (file == "catalog.json" || current is null) _current = current = await FindCatalog(token);
            tag = current.Tag;
            if (!current.Assets.TryGetValue(file, out id)) throw new InvalidDataException($"В выпуске {tag} отсутствует {file}.");
        }
        else
        {
            // Only a verified desktop.json can supply this version.
            tag = "v" + installerVersion;
            if (_access is not null)
            {
                using var release = await JsonAsync("/tags/" + Uri.EscapeDataString(tag), token);
                if (release.RootElement.GetProperty("draft").GetBoolean() || !Assets(release.RootElement).TryGetValue(file, out id))
                    throw new InvalidDataException($"Опубликуйте установщик {file} с тегом {tag}.");
            }
        }
        if (_access is not null) return await ApiAsync($"/assets/{id}", true, token);
        var url = $"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(file)}";
        return await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
    }
}
