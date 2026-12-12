namespace GameStatsTracker.Core.Steam;

public static class SteamImageUrl
{
    public static Uri? ToHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return null;

        string[] domains = ["steamstatic.com", "steamcommunity.com", "steamcdn-a.akamaihd.net", "steamusercontent.com"];
        if (!domains.Any(domain => uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))) return null;

        // Steam's schema still returns http:// URLs for some achievement images.
        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
    }
}
