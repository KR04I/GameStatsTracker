using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

// Public app-wide statistics. Only requested when the player chooses the rarity sort.
public static class AchievementRarity
{
    public static async Task<IReadOnlyDictionary<string, double>> LoadAsync(HttpClient http, int appId, CancellationToken token)
    {
        if (appId <= 0) throw new InvalidDataException("Не указан Steam AppID.");
        using var response = await http.GetAsync($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appId}",
            HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, token);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("achievementpercentages", out var data) &&
            data.ValueKind == JsonValueKind.Object && data.TryGetProperty("achievements", out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var item in items.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var key) && key.ValueKind == JsonValueKind.String &&
                    key.GetString() is { Length: > 0 and <= 160 } id && item.TryGetProperty("percent", out var p) && p.ValueKind == JsonValueKind.Number &&
                    p.TryGetDouble(out double percent) && percent is >= 0 and <= 100) result.TryAdd(id, percent);
        return result;
    }
}
