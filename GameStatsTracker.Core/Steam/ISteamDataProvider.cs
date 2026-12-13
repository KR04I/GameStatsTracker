namespace GameStatsTracker.Core.Steam;

public enum SteamDataAvailability { Available, Private, Unavailable }

public sealed record SteamProfile(string SteamId, string Nickname, string AvatarUrl, bool IsPublic)
{
    public string ProfileUrl => $"https://steamcommunity.com/profiles/{SteamId}/";
}

public sealed record SteamData<T>(T Value, DateTimeOffset RetrievedAt, bool IsStale = false,
    SteamDataAvailability Availability = SteamDataAvailability.Available, string? Message = null);

// UI and cache depend on normalized models, never on Steam's XML/HTML format.
public interface ISteamDataProvider
{
    Task<SteamData<SteamProfile>> GetProfileAsync(string steamId, CancellationToken cancellationToken = default);
    Task<SteamData<SteamAchievementResult>> GetAchievementsAsync(string steamId, int appId,
        CancellationToken cancellationToken = default);
    // Explicit user refresh bypasses normal freshness caches, but never server Retry-After.
    Task<SteamData<SteamAchievementResult>> RefreshAchievementsAsync(string steamId, int appId,
        CancellationToken cancellationToken = default) => GetAchievementsAsync(steamId, appId, cancellationToken);
}

public sealed class SteamCommunityException(string message, DateTimeOffset? retryAt = null) : Exception(message)
{
    public DateTimeOffset? RetryAt { get; } = retryAt;
}
