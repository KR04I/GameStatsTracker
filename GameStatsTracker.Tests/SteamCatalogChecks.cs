using System.Net;
using System.Text.Json;
using GameStatsTracker.Core.Steam;

internal static class SteamCatalogChecks
{
    internal static string Page(int appId = 409710, string id = "ACHIEVEMENT_139", string icon = "color.jpg", int? schemaAppId = null)
    {
        var schema = new { appid = schemaAppId ?? appId, groups = new[] { new { achievements = new[] {
            new { api_name = id, name = "Toaster & <Tub>", description = "Shock an enemy in the water.",
                icon_achieved = icon, icon_unachieved = "gray.jpg" } } } } };
        var queries = new { queries = new[] { new { queryKey = new object[] { "achievements", appId, "schema_v2" }, state = new { data = schema } } } };
        return "<!DOCTYPE html><script nonce=\"abc\" type=\"application/json\" id=\"valve-ssr-data\">" +
            JsonSerializer.Serialize(new { renderContext = new { queryData = JsonSerializer.Serialize(queries) } }) + "</script>";
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        var catalog = SteamCommunityAchievementCatalog.Parse(Page(), 409710);
        var row = catalog.Single();
        check(row is { Id: "ACHIEVEMENT_139", Title: "Toaster & <Tub>", IsUnlocked: null, UnlockedAt: null },
            "Public game page supplies stable API ID, decoded text and no personal progress");
        check(row.IconUrl == "https://shared.fastly.steamstatic.com/community_assets/images/apps/409710/color.jpg" &&
            row.GrayIconUrl.EndsWith("/gray.jpg"), "Public game page supplies colored and gray Steam CDN icons");
        foreach (string invalid in new[] { "<html>Browser challenge</html>", Page(1546970), Page().Replace("schema_v2", "globalpercentages"),
            "<script id='valve-ssr-data'>{bad json}</script>", Page(schemaAppId: 123),
            new string('x', 8 * 1024 * 1024 + 1) })
        {
            bool rejected = false;
            try { SteamCommunityAchievementCatalog.Parse(invalid, 409710); } catch (SteamCommunityException) { rejected = true; }
            check(rejected, "Malformed, oversized or another game's public schema rejected");
        }
        foreach (string file in new[] { "../other.jpg", "https://evil.invalid/icon.jpg", "color.jpg?redirect=evil", "" })
            check(SteamCommunityAchievementCatalog.Parse(Page(icon: file), 409710).Single().IconUrl == "",
                "Public page cannot inject arbitrary image hosts or paths");
        using var http = new HttpClient(new Handler(request =>
        {
            check(request.RequestUri!.AbsoluteUri == "https://steamcommunity.com/stats/409710/achievements/?l=russian" &&
                !request.RequestUri.AbsolutePath.Contains("profiles") && !request.Headers.Contains("Authorization"),
                "Public catalogue needs only App ID, no user profile, key or credentials");
            return new(HttpStatusCode.OK) { Content = new StringContent(Page()) };
        }));
        check((await SteamCommunityAchievementCatalog.LoadAsync(http, 409710)).Single().Id == row.Id, "Public catalogue HTTP and SSR JSON roundtrip");
        using var unavailableHttp = new HttpClient(new Handler(_ => new(HttpStatusCode.TooManyRequests)));
        bool unavailable = false;
        try { await SteamCommunityAchievementCatalog.LoadAsync(unavailableHttp, 409710); } catch (SteamCommunityException) { unavailable = true; }
        check(unavailable, "Steam rate limit is not interpreted as an empty public catalogue");
        Console.WriteLine("PASS public Steam catalogue: SSR JSON, stable IDs, Steam CDN icons, identity guards and anonymous HTTP");
    }

    public static async Task RunLiveAsync(Action<bool, string> check)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        foreach (int appId in new[] { 409710, 1546970 })
        {
            var catalog = await SteamCommunityAchievementCatalog.LoadAsync(http, appId);
            check(catalog.Count > 0 && catalog.All(a => a.IsUnlocked is null && a.UnlockedAt is null), "Live public game schema without player progress");
            var ids = appId == 409710 ? new[] { "ACHIEVEMENT_139", "ACHIEVEMENT_1156", "ACHIEVEMENT_1116", "ACHIEVEMENT_1155" } : new[] { catalog.First().Id };
            foreach (string id in ids)
            {
                var achievement = catalog.Single(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                byte[] bytes = await http.GetByteArrayAsync(achievement.IconUrl);
                using var bitmap = GameStatsTracker.Maps.Avalonia.LocalImages.Decode(bytes, thumbnailWidth: 40);
                check(bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0, "Live Steam achievement icon URL downloads and decodes: " + id);
            }
            Console.WriteLine($"PASS live public Steam: App ID {appId}, {catalog.Count} achievements, {ids.Length} colored CDN icons decoded");
            try
            {
                GameStatsTracker.Core.TrackerLanguage.Set("en", "english", null);
                var translated = await SteamCommunityAchievementCatalog.LoadAsync(http, appId);
                check(translated.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(catalog.Select(a => a.Id)),
                    "Changing locale preserves the live Steam catalog's achievement IDs");
                if (appId == 1546970)
                {
                    var example = translated.Single(a => a.Id.Equals("ach20", StringComparison.OrdinalIgnoreCase));
                    check(!string.IsNullOrWhiteSpace(example.Title) && !GameStatsTracker.Desktop.Localization.Languages.HasRussian(example.Title),
                        "Live Steam supplies the English achievement title");
                    Console.WriteLine($"PASS live public Steam: ACH20 → {example.Title}");
                }
            }
            finally { GameStatsTracker.Core.TrackerLanguage.Set("ru", "russian", null); }
        }
    }

    internal sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return Task.FromResult(respond(request)); }
    }
}
