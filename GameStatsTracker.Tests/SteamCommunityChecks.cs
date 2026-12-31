using System.Net;
using System.Xml.Linq;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Desktop.ViewModels;

internal static class SteamCommunityChecks
{
    private const string Id = "76561198000000000";
    private const int AppId = 1546970;
    private const string Profile = """
        <profile><steamID64>76561198000000000</steamID64><steamID><![CDATA[Игрок <GTA> & Steam]]></steamID>
        <privacyState>public</privacyState><avatarMedium>https://avatars.steamstatic.com/avatar.png</avatarMedium></profile>
        """;
    // Community XML uses closed=1 for unlocked; iconClosed is the colored icon.
    private const string Achievements = """
        <playerstats><privacyState>public</privacyState><game><gameFriendlyName>1546970</gameFriendlyName></game>
        <player><steamID64>76561198000000000</steamID64></player><achievements>
        <achievement closed="1"><apiname>ach01</apiname><name>First Day</name><description>Finish mission</description>
        <iconClosed>http://shared.akamai.steamstatic.com/color.png</iconClosed><iconOpen>http://shared.akamai.steamstatic.com/gray.png</iconOpen>
        <unlockTimestamp>1750637653</unlockTimestamp></achievement>
        <achievement closed="0"><apiname>ach02</apiname><name>Locked</name><unlockTimestamp>1750637653</unlockTimestamp></achievement>
        <achievement><apiname>ach03</apiname><name>Unknown</name></achievement>
        <achievement closed="1"><apiname>ach04</apiname><name>No time</name><unlockTimestamp>9999999999999999</unlockTimestamp></achievement>
        </achievements></playerstats>
        """;

    public static async Task RunAsync(Action<bool, string> check)
    {
        var clock = new Clock();
        var profile = SteamCommunityDataProvider.ParseProfile(XDocument.Parse(Profile), Id);
        check(profile.Nickname == "Игрок <GTA> & Steam" && profile.IsPublic && profile.ProfileUrl.EndsWith(Id + "/"), "Community profile identity and nickname");
        var parsed = SteamCommunityDataProvider.ParseAchievements(XDocument.Parse(Achievements), Id, AppId, clock.GetUtcNow());
        var rows = parsed.Value.Achievements;
        check(rows.Count == 4 && rows[0].IsUnlocked == true && rows[0].UnlockedAt == DateTimeOffset.FromUnixTimeSeconds(1750637653), "Community exact Unix unlock timestamp");
        check(rows[0].IconUrl.EndsWith("/color.png") && rows[0].GrayIconUrl.EndsWith("/gray.png"), "Community iconClosed/iconOpen semantics");
        check(rows[1].IsUnlocked == false && rows[1].UnlockedAt is null, "Community locked time ignored");
        check(rows[2].IsUnlocked is null && parsed.Message is not null, "Community missing status stays unknown");
        check(rows[3].UnlockedAt is null && rows[3].IsUnlocked == true, "Community out-of-range time handled");
        foreach (string altered in new[]
        {
            Achievements.Replace(Id, "76561198000000001"), Achievements.Replace("1546970", "123"),
            Achievements.Replace("ach02", "ach01"), Achievements.Replace("<apiname>ach01</apiname>", "")
        })
        {
            bool rejected = false;
            try { SteamCommunityDataProvider.ParseAchievements(XDocument.Parse(altered), Id, AppId, clock.GetUtcNow()); }
            catch (SteamCommunityException) { rejected = true; }
            check(rejected, "Invalid Community identity/game/catalog rejected");
        }
        var hidden = SteamCommunityDataProvider.ParseAchievements(XDocument.Parse("<playerstats><privacyState>private</privacyState></playerstats>"), Id, AppId, clock.GetUtcNow());
        check(hidden.Availability == SteamDataAvailability.Private && hidden.Value.Achievements.Count == 0, "Private profile not rendered as zero progress");
        var unavailable = SteamCommunityDataProvider.ParseAchievements(XDocument.Parse("<response><error>no stats</error></response>"), Id, AppId, clock.GetUtcNow());
        check(unavailable.Availability == SteamDataAvailability.Unavailable && unavailable.Message!.Contains("Возможные причины"), "Ambiguous Steam error not labeled private");

        var handler = new Handler(request =>
        {
            check(request.RequestUri!.Host == "steamcommunity.com" && !request.RequestUri.Query.Contains("key="), "No API key or API endpoint in Community provider");
            return Xml(request.RequestUri.AbsolutePath.Contains("/stats/") ? Achievements : Profile);
        });
        using var http = new HttpClient(handler);
        string directory = Path.Combine(AppContext.BaseDirectory, "steam-community-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = new SteamCommunityDataProvider(http, clock);
            var cache = new CachedSteamDataProvider(source, Path.Combine(directory, "data"), clock);
            var concurrent = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => cache.GetAchievementsAsync(Id, AppId)));
            check(handler.Calls == 1 && concurrent.All(r => !r.IsStale), "Concurrent Steam refresh coalesced by cache");
            await cache.GetProfileAsync(Id);
            check(handler.Calls == 2, "Profile cached independently of achievements");
            var restored = new CachedSteamDataProvider(source, Path.Combine(directory, "data"), clock);
            var disk = await restored.GetAchievementsAsync(Id, AppId);
            check(handler.Calls == 2 && disk.Value.Achievements[0].UnlockedAt == rows[0].UnlockedAt, "Normalized disk cache roundtrip");
            var locales = new List<string>();
            using (var localizedHttp = new HttpClient(new SteamCatalogChecks.Handler(request =>
            {
                locales.Add(request.RequestUri!.Query);
                return Xml(Achievements);
            })))
            {
                var localized = new CachedSteamDataProvider(new SteamCommunityDataProvider(localizedHttp, clock), Path.Combine(directory, "languages"), clock);
                await localized.GetAchievementsAsync(Id, AppId);
                try
                {
                    GameStatsTracker.Core.TrackerLanguage.Set("en", "english", null);
                    await localized.GetAchievementsAsync(Id, AppId);
                }
                finally { GameStatsTracker.Core.TrackerLanguage.Set("ru", "russian", null); }
                await localized.GetAchievementsAsync(Id, AppId);
                check(locales.Count == 2 && locales[0].Contains("l=russian") && locales[1].Contains("l=english"), "Community cache and requests separated by language");
            }
            handler.Respond = request =>
            {
                check(request.RequestUri!.Query.Contains("refresh=") && request.Headers.CacheControl?.NoCache == true,
                    "Explicit refresh bypasses Community HTTP caches");
                return Xml(Achievements.Replace("closed=\"0\"", "closed=\"1\""));
            };
            var refreshed = await restored.RefreshAchievementsAsync(Id, AppId);
            check(handler.Calls == 3 && refreshed.Value.Achievements.Count(a => a.IsUnlocked == true) == 3 && refreshed.Value.Achievements[2].IsUnlocked is null,
                "Explicit refresh bypasses fresh disk cache and gets new unlocks");
            var updatedCache = await restored.GetAchievementsAsync(Id, AppId);
            check(handler.Calls == 3 && updatedCache.Value.Achievements.Count(a => a.IsUnlocked == true) == 3,
                "Explicit refresh replaces cached achievement progress");
            handler.Respond = request => Xml(request.RequestUri!.AbsolutePath.Contains("/stats/") ? Achievements : Profile);
            int isolatedCalls = handler.Calls;
            bool isolated = false;
            try { await restored.GetAchievementsAsync("76561198000000001", AppId); }
            catch (SteamCommunityException) { isolated = true; }
            check(isolated && handler.Calls == isolatedCalls + 1, "Another account must not receive cached achievements");
            isolatedCalls = handler.Calls;
            try { await restored.GetAchievementsAsync(Id, 123); } catch (SteamCommunityException) { }
            check(handler.Calls == isolatedCalls + 1, "Another app must not receive cached achievements");
            clock.Advance(TimeSpan.FromMinutes(3));
            handler.Respond = _ => throw new HttpRequestException("offline");
            var offline = await restored.GetAchievementsAsync(Id, AppId);
            check(offline.IsStale && offline.RetrievedAt == disk.RetrievedAt && offline.Message!.Contains("текущий прогресс не подтверждён"), "Offline cache explicitly stale with original time");
            int calls = handler.Calls;
            await restored.GetAchievementsAsync(Id, AppId);
            check(handler.Calls == calls, "Error cooldown prevents repeat requests");
            var forcedOffline = await restored.RefreshAchievementsAsync(Id, AppId);
            check(handler.Calls == calls && forcedOffline.IsStale, "Explicit refresh cannot bypass error cooldown");
            clock.Advance(TimeSpan.FromMinutes(2));
            handler.Respond = _ => Xml("<playerstats><privacyState>private</privacyState></playerstats>");
            var nowPrivate = await restored.GetAchievementsAsync(Id, AppId);
            check(!nowPrivate.IsStale && nowPrivate.Availability == SteamDataAvailability.Private && nowPrivate.Value.Achievements.Count == 0, "Private response replaces formerly public cached progress");

            handler.Respond = _ => new(HttpStatusCode.TooManyRequests)
            { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(10)) } };
            var throttled = new SteamCommunityDataProvider(http, clock);
            bool limited = false;
            try { await throttled.GetAchievementsAsync(Id, AppId); }
            catch (SteamCommunityException ex) { limited = ex.RetryAt == clock.GetUtcNow().AddMinutes(10); }
            calls = handler.Calls;
            try { await throttled.GetProfileAsync(Id); } catch (SteamCommunityException) { }
            check(limited && handler.Calls == calls, "429 Retry-After honored across profile and achievements");

            handler.Respond = _ => Xml("<!DOCTYPE profile [<!ENTITY x SYSTEM 'file:///C:/Windows/win.ini'>]><profile>&x;</profile>");
            bool dtd = false;
            try { await new SteamCommunityDataProvider(http).GetProfileAsync(Id); } catch (SteamCommunityException) { dtd = true; }
            check(dtd, "Community XML DTD disabled");
            handler.Respond = _ => Xml("<!DOCTYPE html><html><body>Browser challenge</body></html>");
            bool html = false;
            try { await new SteamCommunityDataProvider(http).GetProfileAsync(Id); } catch (SteamCommunityException) { html = true; }
            check(html, "Steam HTML challenge not treated as empty stats");

            var imageHandler = new Handler(request => new(HttpStatusCode.OK) { Content = new ByteArrayContent(MapChecks.Png) });
            using var imageHttp = new HttpClient(imageHandler);
            var images = new SteamImageCache(imageHttp, Path.Combine(directory, "images"));
            await images.GetAsync("http://shared.akamai.steamstatic.com/test.png");
            await images.GetAsync("https://shared.akamai.steamstatic.com/test.png");
            check(imageHandler.Calls == 1, "Image disk cache shared for HTTP/HTTPS URL");
            check(await images.GetAsync("http://localhost/test.png") is null && imageHandler.Calls == 1, "Image cache rejects non-Steam hosts");

            string vmDirectory = Path.Combine(directory, "vm");
            Directory.CreateDirectory(vmDirectory);
            File.WriteAllText(Path.Combine(vmDirectory, "steam-account.json"), System.Text.Json.JsonSerializer.Serialize(Id));
            var fake = new FixedProvider(profile, parsed);
            using var library = new SteamViewModel(fake, vmDirectory, imageHttp);
            await library.InitializeAsync();
            check(library.IsSignedIn && library.Account == profile.Nickname && library.Avatar != null &&
                library.Achievements.Count == 0 && fake.AchievementRequests == 0, "Library loads Steam profile without game requests");
            using var vm = new SteamViewModel(fake, vmDirectory, imageHttp, 1546970);
            check(vm.IsSignedIn && vm.RefreshCommand.CanExecute(null), "Saved account ready to auto-load without API key");
            await vm.InitializeAsync();
            check(vm.Account == profile.Nickname && vm.Avatar is not null && vm.Achievements.Count == 4, "Saved account auto-loads profile, avatar, achievements");
            check(vm.Achievements[0].Icon is not null && vm.SteamIdDisplay == Id, "Community achievement icon decoded");
            using (var cachedVm = new SteamViewModel(restored, vmDirectory, imageHttp, 1546970))
            {
                string allKnown = Achievements.Replace("<achievement><apiname>ach03", "<achievement closed=\"0\"><apiname>ach03");
                handler.Respond = request => Xml(request.RequestUri!.AbsolutePath.Contains("/stats/")
                    ? (request.RequestUri.Query.Contains("refresh=") ? Achievements.Replace("closed=\"0\"", "closed=\"1\"") : allKnown)
                    : Profile);
                clock.Advance(TimeSpan.FromMinutes(3));
                await cachedVm.InitializeAsync();
                int beforeRefresh = cachedVm.Achievements.Count(a => a.Definition.IsUnlocked == true);
                var savedAt = clock.GetUtcNow();
                var online = handler.Respond;
                handler.Respond = _ => new(HttpStatusCode.TooManyRequests)
                { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30)) } };
                await cachedVm.RefreshCommand.ExecuteAsync(null);
                var unlocked = cachedVm.GetAchievement("ACH01");
                var locked = cachedVm.GetAchievement("ACH02");
                check(unlocked.Color == "#75D99A" && unlocked.Definition.UnlockedAt == rows[0].UnlockedAt &&
                    locked.Color == "#FF647C" && locked.UnlockStatus.StartsWith("Не получено"),
                    "Steam 429 preserves saved green and red highlights and the unlock time");
                check(unlocked.CachedAt == savedAt && locked.UnlockStatus.Contains(savedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")) &&
                    cachedVm.Progress == "Получено 2 из 4 · сохранённые данные" && cachedVm.Status.Contains("текущий прогресс не подтверждён"),
                    "Saved progress includes its timestamp and is visibly marked as historical");
                check(unlocked.ConfirmedUnlock is null && locked.ConfirmedUnlock is null,
                    "Historical colors cannot confirm current map or completion progress");
                int limitedCalls = handler.Calls;
                await cachedVm.RefreshCommand.ExecuteAsync(null);
                check(handler.Calls == limitedCalls && cachedVm.GetAchievement("ach01").Color == "#75D99A",
                    "Refresh during Steam cooldown keeps the last known highlight without another request");
                handler.Respond = online;
                clock.Advance(TimeSpan.FromSeconds(31));
                await cachedVm.RefreshCommand.ExecuteAsync(null);
                check(cachedVm.Achievements.Count(a => a.Definition.IsUnlocked == true) > beforeRefresh,
                    "Refresh button fetches new unlocks despite fresh cache");
                check(cachedVm.GetAchievement("ach02").ConfirmedUnlock == true && cachedVm.GetAchievement("ach03").Color == "#8F96A3" &&
                    !cachedVm.Progress.Contains("сохранённые данные"), "Success replaces cached status and keeps unknown achievements gray");
                handler.Respond = _ => Xml("<playerstats><privacyState>private</privacyState></playerstats>");
                await cachedVm.RefreshCommand.ExecuteAsync(null);
                check(cachedVm.Achievements.Count == 0 && cachedVm.GetAchievement("ach01").Definition.IsUnlocked is null,
                    "A private reply clears the previously visible Steam progress");
            }
            library.SignOutCommand.Execute(null);
            check(!library.IsSignedIn && library.Avatar == null, "Steam sign-out from the library clears the profile");
            check(!vm.IsSignedIn && vm.Achievements.Count == 0 && vm.Avatar is null && !File.Exists(Path.Combine(vmDirectory, "steam-account.json")), "Sign-out clears visible profile and progress");
            check(!vm.RefreshCommand.CanExecute(null), "Signed-out account cannot load personal achievements");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)) File.Delete(file);
            foreach (string child in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories).OrderByDescending(p => p.Length)) Directory.Delete(child);
            Directory.Delete(directory);
        }
        Console.WriteLine("PASS Steam Community: XML identities, exact times, privacy, cache, cooldown, icons, profile and UI model");
    }

    public static async Task RunLiveAsync(Action<bool, string> check)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var provider = new SteamCommunityDataProvider(http);
        // Public profile found on Steam Community, not credentials or the user's saved account.
        const string publicId = "76561198106007494";
        var profile = await provider.GetProfileAsync(publicId);
        var data = await provider.GetAchievementsAsync(publicId, AppId);
        check(profile.Value.SteamId == publicId && !string.IsNullOrWhiteSpace(profile.Value.Nickname), "Live Community profile");
        check(data.Availability == SteamDataAvailability.Available && data.Value.Achievements.Count == 29, "Live GTA III Community catalogue");
        check(data.Value.Achievements.Any(a => a.IsUnlocked == true && a.UnlockedAt is not null), "Live Community exact unlock timestamps");
        var uri = SteamImageUrl.ToHttps(data.Value.Achievements[0].IconUrl)!;
        var bytes = await http.GetByteArrayAsync(uri);
        using var stream = new MemoryStream(bytes);
        using var bitmap = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 64);
        check(bitmap.PixelSize.Width == 64, "Live Community CDN icon decoded");
        Console.WriteLine("PASS live Steam Community: public profile, 29 achievements, timestamps and CDN image");
    }

    private static HttpResponseMessage Xml(string xml) => new(HttpStatusCode.OK) { Content = new StringContent(xml) };
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-12-12T12:00:00Z");
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan interval) => _now += interval;
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = respond;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return Task.FromResult(Respond(request)); }
    }
    private sealed class FixedProvider(SteamProfile profile, SteamData<SteamAchievementResult> achievements) : ISteamDataProvider
    {
        public Task<SteamData<SteamProfile>> GetProfileAsync(string steamId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SteamData<SteamProfile>(profile, DateTimeOffset.UtcNow));
        public int AchievementRequests { get; private set; }
        public Task<SteamData<SteamAchievementResult>> GetAchievementsAsync(string steamId, int appId, CancellationToken cancellationToken = default)
        {
            AchievementRequests++;
            return Task.FromResult(achievements);
        }
    }
}
