using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStatsTracker.Core.Steam;

/// <summary>The public game's achievement page, not a player's statistics. No API key or Steam ID.</summary>
public static partial class SteamCommunityAchievementCatalog
{
    private const int MaxPageBytes = 8 * 1024 * 1024;

    public static async Task<IReadOnlyList<SteamAchievement>> LoadAsync(HttpClient http, int appId, CancellationToken token = default)
    {
        if (appId <= 0) throw new ArgumentOutOfRangeException(nameof(appId));
        try
        {
            using var response = await http.GetAsync($"https://steamcommunity.com/stats/{appId}/achievements/?l={TrackerLanguage.SteamName}", HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
                throw new SteamCommunityException("Steam не предоставил страницу достижений. Повторите загрузку позже.");
            using var stream = await response.Content.ReadAsStreamAsync(token);
            using var bytes = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, token)) > 0)
            {
                if (bytes.Length + count > MaxPageBytes) throw new SteamCommunityException("Страница достижений Steam слишком большая.");
                bytes.Write(buffer, 0, count);
            }
            return Parse(Encoding.UTF8.GetString(bytes.ToArray()), appId);
        }
        catch (HttpRequestException) { throw new SteamCommunityException("Не удалось подключиться к странице достижений Steam."); }
    }

    public static IReadOnlyList<SteamAchievement> Parse(string html, int appId)
    {
        if (appId <= 0) throw new ArgumentOutOfRangeException(nameof(appId));
        const string unavailable = "Steam не вернул каталог с ID достижений. Повторите позже или загрузите каталог через Steam Web API Key в меню «Данные».";
        if (html.Length > MaxPageBytes) throw new SteamCommunityException("Страница достижений Steam слишком большая.");
        try
        {
            // Read only Valve's JSON hydration data; never execute page scripts or match icons by title/order.
            var script = SsrData().Match(html);
            if (!script.Success) throw new SteamCommunityException(unavailable);
            using var page = JsonDocument.Parse(script.Groups[1].Value);
            if (!page.RootElement.TryGetProperty("renderContext", out var context) ||
                !context.TryGetProperty("queryData", out var queryData) || queryData.ValueKind != JsonValueKind.String)
                throw new SteamCommunityException(unavailable);
            using var queries = JsonDocument.Parse(queryData.GetString()!);
            if (!queries.RootElement.TryGetProperty("queries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                throw new SteamCommunityException(unavailable);
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("queryKey", out var key) || key.ValueKind != JsonValueKind.Array || key.GetArrayLength() != 3 ||
                    key[0].ValueKind != JsonValueKind.String || key[0].GetString() != "achievements" ||
                    key[1].ValueKind != JsonValueKind.Number || !key[1].TryGetInt32(out int gameId) || gameId != appId ||
                    key[2].ValueKind != JsonValueKind.String || key[2].GetString() != "schema_v2" ||
                    !entry.TryGetProperty("state", out var state) || !state.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("appid", out var identity) || identity.ValueKind != JsonValueKind.Number ||
                    !identity.TryGetInt32(out int schemaAppId) || schemaAppId != appId ||
                    !data.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array) continue;
                var rows = new List<SteamAchievement>();
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var group in groups.EnumerateArray())
                {
                    if (!group.TryGetProperty("achievements", out var achievements) || achievements.ValueKind != JsonValueKind.Array) continue;
                    foreach (var achievement in achievements.EnumerateArray())
                    {
                        string Text(string name) => achievement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
                        string id = Text("api_name"), title = Text("name");
                        if (string.IsNullOrWhiteSpace(id) || id.Length > 160 || !ids.Add(id) || rows.Count >= 20000)
                            throw new SteamCommunityException("Некорректные ID достижений на странице Steam.");
                        string Icon(string name)
                        {
                            string file = Text(name);
                            return IconFile().IsMatch(file) ? $"https://shared.fastly.steamstatic.com/community_assets/images/apps/{appId}/{file}" : "";
                        }
                        rows.Add(new(id, string.IsNullOrWhiteSpace(title) ? id : title, Text("description"),
                            Icon("icon_achieved"), Icon("icon_unachieved"), null, null));
                    }
                }
                if (rows.Count > 0) return rows;
            }
            throw new SteamCommunityException(unavailable);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or RegexMatchTimeoutException)
        { throw new SteamCommunityException(unavailable); }
    }

    [GeneratedRegex("<script\\b[^>]*\\bid\\s*=\\s*[\"']valve-ssr-data[\"'][^>]*>(.*?)</script\\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SsrData();
    [GeneratedRegex("^[a-zA-Z0-9_-]{1,100}\\.(?:jpg|jpeg|png)$", RegexOptions.CultureInvariant)]
    private static partial Regex IconFile();
}
