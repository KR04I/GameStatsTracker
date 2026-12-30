using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;

namespace GameStatsTracker.Core.Steam;

public sealed class SteamCommunityDataProvider(HttpClient http, TimeProvider? timeProvider = null) : ISteamDataProvider
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _requests = new(1);
    private DateTimeOffset _retryAt;

    public async Task<SteamData<SteamProfile>> GetProfileAsync(string steamId, CancellationToken cancellationToken = default)
    {
        Validate(steamId);
        var document = await GetXmlAsync($"profiles/{steamId}/?xml=1", cancellationToken);
        return new(ParseProfile(document, steamId), _clock.GetUtcNow());
    }

    public async Task<SteamData<SteamAchievementResult>> GetAchievementsAsync(string steamId, int appId,
        CancellationToken cancellationToken = default)
        => await LoadAchievementsAsync(steamId, appId, false, cancellationToken);

    public Task<SteamData<SteamAchievementResult>> RefreshAchievementsAsync(string steamId, int appId,
        CancellationToken cancellationToken = default) => LoadAchievementsAsync(steamId, appId, true, cancellationToken);

    private async Task<SteamData<SteamAchievementResult>> LoadAchievementsAsync(string steamId, int appId,
        bool forceRefresh, CancellationToken cancellationToken)
    {
        Validate(steamId);
        if (appId <= 0) throw new ArgumentOutOfRangeException(nameof(appId));
        string refresh = forceRefresh ? "&refresh=" + Guid.NewGuid().ToString("N") : "";
        var document = await GetXmlAsync($"profiles/{steamId}/stats/{appId}/?xml=1&l={TrackerLanguage.SteamName}" + refresh, cancellationToken);
        return ParseAchievements(document, steamId, appId, _clock.GetUtcNow());
    }

    public static SteamProfile ParseProfile(XDocument document, string steamId)
    {
        var profile = document.Root;
        if (profile?.Name != "profile" || profile.Element("steamID64")?.Value != steamId)
            throw new SteamCommunityException("Steam не вернул ожидаемый профиль. Повторите загрузку позже.");
        string nickname = profile.Element("steamID")?.Value.Trim() ?? "";
        return new(steamId, string.IsNullOrWhiteSpace(nickname) ? $"Steam ID: {steamId}" : nickname,
            profile.Element("avatarMedium")?.Value ?? "", profile.Element("privacyState")?.Value == "public");
    }

    public static SteamData<SteamAchievementResult> ParseAchievements(XDocument document, string steamId, int appId,
        DateTimeOffset retrievedAt)
    {
        var root = document.Root;
        const string privateMessage = "Steam не предоставил игровой прогресс. Откройте профиль и «Доступ к игровой информации» в настройках приватности, затем нажмите «Проверить снова».";
        SteamData<SteamAchievementResult> Empty(SteamDataAvailability availability, string message) =>
            new(new(Array.Empty<SteamAchievement>(), message), retrievedAt, Availability: availability, Message: message);

        if (root?.Name == "response" && root.Element("error") is not null)
            return Empty(SteamDataAvailability.Unavailable, "Steam не предоставил статистику игры. Возможные причины: закрытая игровая информация, игра не запускалась или отсутствует в аккаунте. Проверьте приватность и страницу игры в профиле.");
        if (root?.Name != "playerstats")
            throw new SteamCommunityException("Формат страницы достижений Steam изменился или вместо данных пришла страница ошибки.");
        string? identity = root.Element("player")?.Element("steamID64")?.Value;
        if (identity is not null && identity != steamId)
            throw new SteamCommunityException("Steam вернул статистику другого профиля.");
        string? game = root.Element("game")?.Element("gameFriendlyName")?.Value;
        if (game is not null && game != appId.ToString(CultureInfo.InvariantCulture))
            throw new SteamCommunityException("Steam вернул статистику другой игры.");
        string? privacy = root.Element("privacyState")?.Value;
        if (privacy is "private" or "friendsonly") return Empty(SteamDataAvailability.Private, privateMessage);
        if (privacy != "public" || identity is null || game is null)
            return Empty(SteamDataAvailability.Unavailable, privateMessage);
        var elements = root.Element("achievements")?.Elements("achievement").ToArray();
        if (elements is null || elements.Length == 0)
            return Empty(SteamDataAvailability.Unavailable, "Steam не вернул достижения этой игры. Проверьте игровую информацию и наличие статистики в профиле.");
        var rows = new List<SteamAchievement>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in elements)
        {
            string id = element.Element("apiname")?.Value ?? "";
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                throw new SteamCommunityException("Некорректный каталог достижений Steam. Повторите загрузку позже.");
            bool? unlocked = element.Attribute("closed")?.Value switch { "1" => true, "0" => false, _ => null };
            DateTimeOffset? time = null;
            if (unlocked == true && long.TryParse(element.Element("unlockTimestamp")?.Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) && seconds > 0 && seconds <= 253402300799)
                time = DateTimeOffset.FromUnixTimeSeconds(seconds);
            // In Community XML 'closed=1' / iconClosed means an unlocked achievement.
            rows.Add(new(id, element.Element("name")?.Value ?? id, element.Element("description")?.Value ?? "Скрытое достижение",
                element.Element("iconClosed")?.Value ?? "", element.Element("iconOpen")?.Value ?? "", unlocked, time));
        }
        string? warning = rows.Any(r => r.IsUnlocked is null) ? "Steam не сообщил статус части достижений." : null;
        return new(new(rows, warning), retrievedAt, Message: warning);
    }

    private async Task<XDocument> GetXmlAsync(string relative, CancellationToken token)
    {
        await _requests.WaitAsync(token);
        try
        {
            if (_clock.GetUtcNow() < _retryAt)
                throw new SteamCommunityException($"Steam временно ограничил запросы. Повторите после {_retryAt.ToLocalTime():HH:mm:ss}.", _retryAt);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://steamcommunity.com/" + relative);
            request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            {
                var now = _clock.GetUtcNow();
                _retryAt = response.Headers.RetryAfter?.Date ?? now + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(5));
                if (_retryAt <= now) _retryAt = now.AddMinutes(1);
                throw new SteamCommunityException($"Steam временно ограничил доступ. Повторите после {_retryAt.ToLocalTime():HH:mm:ss}.", _retryAt);
            }
            if (!response.IsSuccessStatusCode)
                throw new SteamCommunityException("Steam Community временно недоступен. Повторите загрузку позже.");
            using var stream = await response.Content.ReadAsStreamAsync(token);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4_000_000
            });
            try { return await XDocument.LoadAsync(reader, LoadOptions.None, token); }
            catch (XmlException)
            { throw new SteamCommunityException("Steam вернул не XML-данные: возможно, страница изменилась или требуется проверка в браузере. Попробуйте позже."); }
        }
        finally { _requests.Release(); }
    }

    private static void Validate(string id)
    {
        if (!SteamOpenId.IsSteamId(id)) throw new ArgumentException("Некорректный Steam ID.", nameof(id));
    }
}
