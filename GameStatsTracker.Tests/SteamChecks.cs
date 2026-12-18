using System.Net;
using GameStatsTracker.Core.Steam;

internal static class SteamChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        const string id = "76561198000000000";
        const string key = "0123456789ABCDEF0123456789ABCDEF";
        const string schema = """
            {"game":{"availableGameStats":{"achievements":[
              {"name":"FIRST","displayName":"Первый день","description":"Пройти миссию","icon":"https://cdn.steamstatic.com/first.jpg","icongray":"https://cdn.steamstatic.com/gray.jpg"},
              {"name":"LAST","displayName":"Последний"},
              {"name":"UNKNOWN","displayName":"Без данных"}
            ]}}}
            """;
        const string player = """
            {"playerstats":{"success":true,"achievements":[
              {"apiname":"LAST","achieved":0,"unlocktime":0},
              {"apiname":"FIRST","achieved":1,"unlocktime":1700000000}
            ]}}
            """;
        var handler = new FakeHandler(request =>
        {
            check(request.RequestUri!.Scheme == "https" && request.RequestUri.Host == "api.steampowered.com", "Steam API HTTPS endpoint");
            check(request.RequestUri.Query.Contains("appid=1546970"), "Steam GTA III DE app ID");
            return new(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri.AbsolutePath.Contains("GetSchemaForGame") ? schema : player) };
        });
        using var http = new HttpClient(handler);
        var api = new SteamApiClient(http, 1546970);
        var result = await api.GetAchievementsAsync(key, id);
        check(result.Achievements.Count == 3 && result.Warning is null, "Steam catalogue merge");
        var first = result.Achievements[0];
        check(first.IsUnlocked == true && first.UnlockedAt == DateTimeOffset.FromUnixTimeSeconds(1700000000), "Steam unlock timestamp");
        check(result.Achievements[1].IsUnlocked == false && result.Achievements[1].UnlockedAt is null, "Steam locked achievement");
        check(result.Achievements[2].IsUnlocked is null, "Missing player data must stay unknown");
        var row = new GameStatsTracker.Desktop.ViewModels.SteamAchievementViewModel(first);
        check(row.Color == "#75D99A" && row.UnlockStatus.Contains(first.UnlockedAt!.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")), "Achievement UI local timestamp and color");
        var locked = new GameStatsTracker.Desktop.ViewModels.SteamAchievementViewModel(result.Achievements[1]);
        check(locked.Color == "#FF647C" && locked.UnlockStatus == "Не получено", "Locked achievement UI");
        int calls = handler.Calls;
        var anonymous = await api.GetAchievementsAsync(key, null);
        check(handler.Calls == calls + 1 && anonymous.Achievements.All(a => a.IsUnlocked is null), "Anonymous catalogue must not request player stats");
        bool badKey = false;
        try { await api.GetAchievementsAsync("wrong", id); }
        catch (InvalidOperationException) { badKey = true; }
        check(badKey, "Invalid Steam key rejected locally");

        using var privateHttp = new HttpClient(new FakeHandler(request => new(HttpStatusCode.OK)
        { Content = new StringContent(request.RequestUri!.AbsolutePath.Contains("GetSchemaForGame") ? schema : "{\"playerstats\":{\"success\":false,\"error\":\"Profile is not public\"}}") }));
        var hidden = await new SteamApiClient(privateHttp, 1546970).GetAchievementsAsync(key, id);
        check(hidden.Warning is not null && hidden.Achievements.All(a => a.IsUnlocked is null), "Private profile must not look locked");
        using var deniedHttp = new HttpClient(new FakeHandler(_ => new(HttpStatusCode.Forbidden)));
        bool denied = false;
        try { await new SteamApiClient(deniedHttp, 1546970).GetAchievementsAsync(key, id); }
        catch (InvalidOperationException ex) { denied = !ex.Message.Contains(key); }
        check(denied, "API key errors must not leak secrets");

        string callback = "http://127.0.0.1:12345/steam/random/";
        var fields = new Dictionary<string, string>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.mode"] = "id_res", ["openid.op_endpoint"] = SteamOpenId.Endpoint,
            ["openid.return_to"] = callback, ["openid.identity"] = "https://steamcommunity.com/openid/id/" + id,
            ["openid.claimed_id"] = "https://steamcommunity.com/openid/id/" + id,
            ["openid.response_nonce"] = "2026-12-12T12:00:00Znonce", ["openid.assoc_handle"] = "handle",
            ["openid.signed"] = "op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle", ["openid.sig"] = "signature"
        };
        var verificationHandler = new FakeHandler(request =>
        {
            check(request.Method == HttpMethod.Post && request.RequestUri!.ToString() == SteamOpenId.Endpoint, "OpenID verified only at official Steam endpoint");
            return new(HttpStatusCode.OK) { Content = new StringContent("ns:http://specs.openid.net/auth/2.0\nis_valid:true\n") };
        });
        using var verificationHttp = new HttpClient(verificationHandler);
        var auth = new SteamOpenId(verificationHttp);
        check(await auth.VerifyAsync(fields, callback, default) == id, "Steam OpenID verified identity");
        foreach (var field in new[] { "openid.return_to", "openid.op_endpoint", "openid.claimed_id", "openid.identity", "openid.signed", "openid.mode", "openid.ns" })
        {
            var altered = new Dictionary<string, string>(fields) { [field] = "https://evil.invalid/" };
            bool rejected = false;
            try { await auth.VerifyAsync(altered, callback, default); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, "Forged OpenID field accepted: " + field);
        }
        check(verificationHandler.Calls == 1, "Invalid OpenID must be rejected before network verification");
        using var forgedHttp = new HttpClient(new FakeHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent("is_valid:false\n") }));
        bool invalidSignature = false;
        try { await new SteamOpenId(forgedHttp).VerifyAsync(fields, callback, default); }
        catch (InvalidDataException) { invalidSignature = true; }
        check(invalidSignature, "OpenID signature failure accepted");
        check(!SteamOpenId.IsSteamId("76561198000000000&key=secret"), "Steam ID validation");

        foreach (string host in new[] { "cdn.akamai.steamstatic.com", "steamcdn-a.akamaihd.net", "cdn.fastly.steamstatic.com", "steamcommunity.com", "images.steamusercontent.com" })
        {
            var image = SteamImageUrl.ToHttps($"http://{host}/steamcommunity/public/images/apps/1546970/test.jpg");
            check(image is not null && image.Scheme == "https" && image.Host == host && image.IsDefaultPort, "Steam HTTP icon upgrade: " + host);
        }
        check(SteamImageUrl.ToHttps("https://cdn.fastly.steamstatic.com/icon.jpg")?.AbsoluteUri == "https://cdn.fastly.steamstatic.com/icon.jpg", "Steam HTTPS image preserved");
        foreach (string url in new[] { "file:///C:/test.png", "https://steamstatic.com.evil.invalid/icon.jpg", "http://127.0.0.1/icon", "https://evilsteamcommunity.com/icon", "https://user@cdn.steamstatic.com/icon", "https://cdn.steamstatic.com:8443/icon" })
            check(SteamImageUrl.ToHttps(url) is null, "Untrusted image URL accepted: " + url);

        using var profileHttp = new HttpClient(new FakeHandler(request =>
        {
            check(request.RequestUri!.ToString() == $"https://steamcommunity.com/profiles/{id}/?xml=1", "Public Steam profile endpoint without API key");
            return new(HttpStatusCode.OK) { Content = new StringContent($"<profile><steamID64>{id}</steamID64><steamID><![CDATA[Игрок <GTA> & Steam]]></steamID></profile>") };
        }));
        check(await new SteamApiClient(profileHttp, 1546970).GetProfileNameAsync(id) == "Игрок <GTA> & Steam", "Steam nickname XML/Unicode decoding");
        using var wrongProfileHttp = new HttpClient(new FakeHandler(_ => new(HttpStatusCode.OK)
        { Content = new StringContent("<profile><steamID64>76561198000000001</steamID64><steamID>Wrong user</steamID></profile>") }));
        check(await new SteamApiClient(wrongProfileHttp, 1546970).GetProfileNameAsync(id) is null, "Mismatched profile nickname rejected");
        using var emptyProfileHttp = new HttpClient(new FakeHandler(_ => new(HttpStatusCode.OK)
        { Content = new StringContent($"<profile><steamID64>{id}</steamID64><steamID> </steamID></profile>") }));
        check(await new SteamApiClient(emptyProfileHttp, 1546970).GetProfileNameAsync(id) is null, "Missing nickname uses fallback");
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond(request));
        }
    }
}
