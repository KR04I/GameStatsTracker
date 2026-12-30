using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

/// <summary>Game schema only: no account identity or player progress.</summary>
public sealed class SteamAchievementCatalog(HttpClient http)
{
    public async Task<IReadOnlyList<SteamAchievement>> LoadAsync(int appId, string apiKey, CancellationToken token = default)
    {
        if (appId <= 0) throw new ArgumentException("Введите положительный Steam App ID.");
        if (apiKey.Length != 32 || !apiKey.All(Uri.IsHexDigit))
            throw new ArgumentException("Для каталога по App ID нужен Steam Web API Key (32 шестнадцатеричных символа). Профиль и владение игрой не требуются.");
        // Never log this URL or propagate HTTP exceptions containing the API key.
        try
        {
            using var response = await http.GetAsync($"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={apiKey}&appid={appId}&l={TrackerLanguage.SteamName}", HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
                throw new SteamCommunityException("Steam не предоставил каталог. Проверьте Web API Key и App ID.");
            using var input = await response.Content.ReadAsStreamAsync(token);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(buffer, token)) > 0)
            {
                if (output.Length + count > 4 * 1024 * 1024) throw new SteamCommunityException("Каталог Steam слишком большой.");
                output.Write(buffer, 0, count);
            }
            return Parse(output.ToArray());
        }
        catch (HttpRequestException) { throw new SteamCommunityException("Не удалось подключиться к Steam Web API."); }
        catch (JsonException) { throw new SteamCommunityException("Steam вернул некорректный каталог."); }
    }

    public static IReadOnlyList<SteamAchievement> Parse(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (!document.RootElement.TryGetProperty("game", out var game) ||
            !game.TryGetProperty("availableGameStats", out var stats) ||
            !stats.TryGetProperty("achievements", out var achievements) || achievements.ValueKind != JsonValueKind.Array)
            throw new SteamCommunityException("Для этого App ID Steam не вернул каталог достижений.");
        var result = new List<SteamAchievement>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in achievements.EnumerateArray())
        {
            string Text(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            string id = Text("name"), title = Text("displayName");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 160 || !ids.Add(id) || result.Count >= 20000)
                throw new SteamCommunityException("Некорректные ID достижений в каталоге Steam.");
            result.Add(new(id, string.IsNullOrWhiteSpace(title) ? id : title, Text("description"), Text("icon"), Text("icongray"), null, null));
        }
        return result;
    }
}
