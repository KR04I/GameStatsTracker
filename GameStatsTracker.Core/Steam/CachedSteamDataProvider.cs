using System.Text.Json;

namespace GameStatsTracker.Core.Steam;

// Shared by Community and future server implementations. Account/app-specific cache keys prevent leaks.
public sealed class CachedSteamDataProvider(ISteamDataProvider source, string directory, TimeProvider? timeProvider = null) : ISteamDataProvider
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<string, object> _memory = [];
    private readonly Dictionary<string, DateTimeOffset> _retryAfter = [];

    public Task<SteamData<SteamProfile>> GetProfileAsync(string steamId, CancellationToken cancellationToken = default) =>
        GetAsync($"profile-{Validated(steamId)}", TimeSpan.FromHours(6), () => source.GetProfileAsync(steamId, cancellationToken), cancellationToken);

    public Task<SteamData<SteamAchievementResult>> GetAchievementsAsync(string steamId, int appId, CancellationToken cancellationToken = default)
        => GetAchievementsAsync(steamId, appId, false, cancellationToken);

    public Task<SteamData<SteamAchievementResult>> RefreshAchievementsAsync(string steamId, int appId, CancellationToken cancellationToken = default)
        => GetAchievementsAsync(steamId, appId, true, cancellationToken);

    private Task<SteamData<SteamAchievementResult>> GetAchievementsAsync(string steamId, int appId, bool forceRefresh, CancellationToken cancellationToken)
    {
        if (appId <= 0) throw new ArgumentOutOfRangeException(nameof(appId));
        return GetAsync($"achievements-{Validated(steamId)}-{appId}", TimeSpan.FromMinutes(2),
            () => forceRefresh ? source.RefreshAchievementsAsync(steamId, appId, cancellationToken) : source.GetAchievementsAsync(steamId, appId, cancellationToken), cancellationToken, forceRefresh);
    }

    private async Task<SteamData<T>> GetAsync<T>(string key, TimeSpan ttl, Func<Task<SteamData<T>>> load, CancellationToken token, bool forceRefresh = false)
    {
        await _gate.WaitAsync(token);
        try
        {
            // Read the locale after entering the queue, immediately before the provider starts the request.
            // Existing unsuffixed files were written exclusively by the Russian provider.
            if (key.StartsWith("achievements-", StringComparison.Ordinal) && TrackerLanguage.Code is { } code && code != "ru")
                key += "-" + code;
            string path = Path.Combine(directory, key + ".json");
            SteamData<T>? cached = _memory.TryGetValue(key, out var value) ? value as SteamData<T> : Read<T>(path);
            if (cached is not null) _memory[key] = cached;
            var now = _clock.GetUtcNow();
            if (_retryAfter.TryGetValue(key, out var retry) && now < retry)
            {
                if (cached is not null) return Stale(cached, $"Повторная загрузка доступна после {retry.ToLocalTime():HH:mm:ss}.");
                throw new SteamCommunityException($"Повторите загрузку после {retry.ToLocalTime():HH:mm:ss}.", retry);
            }
            if (!forceRefresh && cached is not null && now >= cached.RetrievedAt && now - cached.RetrievedAt < ttl) return cached;
            try
            {
                var fresh = await load();
                token.ThrowIfCancellationRequested();
                _memory[key] = fresh; _retryAfter.Remove(key);
                Write(path, fresh);
                return fresh;
            }
            catch (Exception ex) when (ex is SteamCommunityException or HttpRequestException || ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                _retryAfter[key] = ex is SteamCommunityException { RetryAt: { } at } ? at : now.AddMinutes(1);
                if (cached is null) throw;
                return Stale(cached, ex is SteamCommunityException ? ex.Message : "Не удалось связаться со Steam.");
            }
        }
        finally { _gate.Release(); }
    }

    private static SteamData<T> Stale<T>(SteamData<T> cached, string reason) => cached with
    { IsStale = true, Message = $"{reason} Показаны сохранённые данные от {cached.RetrievedAt.ToLocalTime():dd.MM.yyyy HH:mm:ss}; текущий прогресс не подтверждён." };

    private static SteamData<T>? Read<T>(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<SteamData<T>>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static void Write<T>(string path, SteamData<T> data)
    {
        string temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(data));
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Cache is optional. */ }
    }

    private static string Validated(string id) => SteamOpenId.IsSteamId(id) ? id : throw new ArgumentException("Некорректный Steam ID.");
}
