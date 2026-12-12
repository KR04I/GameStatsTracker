using System.Net;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace GameStatsTracker.Core.Steam;

public sealed record SteamAchievement(string Id, string Title, string Description, string IconUrl,
    string GrayIconUrl, bool? IsUnlocked, DateTimeOffset? UnlockedAt);
public sealed record SteamAchievementResult(IReadOnlyList<SteamAchievement> Achievements, string? Warning);

public sealed class SteamApiClient(HttpClient http)
{
    public const int Gta3AppId = 1546970;

    public async Task<string?> GetProfileNameAsync(string steamId, CancellationToken cancellationToken = default)
    {
        if (!SteamOpenId.IsSteamId(steamId)) throw new InvalidDataException("Некорректный Steam ID.");
        // Public profile XML does not require an API key, unlike GetPlayerSummaries.
        using var response = await http.GetAsync($"https://steamcommunity.com/profiles/{steamId}/?xml=1", cancellationToken);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Профиль Steam временно недоступен.");
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = 2_000_000
        });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
        var profile = document.Root;
        if (profile?.Name != "profile" || profile.Element("steamID64")?.Value != steamId) return null;
        string? name = profile.Element("steamID")?.Value.Trim();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    public async Task<SteamAchievementResult> GetAchievementsAsync(string apiKey, string? steamId,
        CancellationToken cancellationToken = default)
    {
        if (apiKey.Length != 32 || !apiKey.All(Uri.IsHexDigit))
            throw new InvalidOperationException("Введите Steam Web API Key (32 шестнадцатеричных символа).");
        var key = Uri.EscapeDataString(apiKey);
        using var schema = await GetAsync($"ISteamUserStats/GetSchemaForGame/v2/?key={key}&appid={Gta3AppId}&l=russian", cancellationToken);
        if (!schema.RootElement.TryGetProperty("game", out var game) ||
            !game.TryGetProperty("availableGameStats", out var stats) ||
            !stats.TryGetProperty("achievements", out var definitions))
            throw new InvalidDataException("Steam не вернул каталог достижений GTA III Definitive Edition.");

        var states = new Dictionary<string, (bool, DateTimeOffset?)>(StringComparer.Ordinal);
        string? warning = null;
        if (steamId is not null)
        {
            if (!SteamOpenId.IsSteamId(steamId)) throw new InvalidDataException("Некорректный Steam ID.");
            try
            {
                using var player = await GetAsync($"ISteamUserStats/GetPlayerAchievements/v1/?key={key}&steamid={steamId}&appid={Gta3AppId}&l=russian", cancellationToken);
                var data = player.RootElement.GetProperty("playerstats");
                if (!data.TryGetProperty("success", out var success) || !success.GetBoolean() ||
                    !data.TryGetProperty("achievements", out var achievements))
                    warning = "Прогресс недоступен. Откройте профиль и «Доступ к игровой информации» в настройках приватности Steam; убедитесь, что игра есть в библиотеке.";
                else
                    foreach (var item in achievements.EnumerateArray())
                    {
                        bool unlocked = item.GetProperty("achieved").GetInt32() == 1;
                        long time = item.TryGetProperty("unlocktime", out var value) ? value.GetInt64() : 0;
                        states[item.GetProperty("apiname").GetString()!] = (unlocked,
                            unlocked && time > 0 ? DateTimeOffset.FromUnixTimeSeconds(time) : null);
                    }
            }
            catch (HttpRequestException)
            {
                warning = "Каталог загружен, но Steam не предоставил личный прогресс. Проверьте сеть и приватность игровой информации.";
            }
        }
        var result = new List<SteamAchievement>();
        foreach (var item in definitions.EnumerateArray())
        {
            string id = item.GetProperty("name").GetString()!;
            bool known = states.TryGetValue(id, out var state);
            result.Add(new(id, Text(item, "displayName", id), Text(item, "description", "Скрытое достижение"),
                Text(item, "icon"), Text(item, "icongray"), known ? state.Item1 : null, known ? state.Item2 : null));
        }
        return new(result, warning);
    }

    private async Task<JsonDocument> GetAsync(string relative, CancellationToken token)
    {
        using var response = await http.GetAsync("https://api.steampowered.com/" + relative, token);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Steam отклонил API-ключ. Проверьте ключ на steamcommunity.com/dev/apikey.");
        // Do not expose request URLs: they contain the API key.
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Steam API временно недоступен.");
        using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    private static string Text(JsonElement item, string name, string fallback = "") =>
        item.TryGetProperty(name, out var value) ? value.GetString() ?? fallback : fallback;
}
