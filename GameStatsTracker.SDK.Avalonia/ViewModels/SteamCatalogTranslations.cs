using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStatsTracker.Core;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class SteamViewModel
{
    // Match public metadata only by API name. No Steam ID or personal progress belongs in this cache.
    private sealed record PublicText(string Id, string Title, string Description, string IconUrl);
    private readonly HashSet<string> _requestsByLanguage = [];

    internal async Task PrepareCatalogAsync(IReadOnlyList<SteamAchievementViewModel> rows)
    {
        if (_disposed || rows.Count == 0 || ReferenceEquals(rows, Achievements)) return;
        string language = TrackerLanguage.Code;
        if (!IsSignedIn && _appId > 0 && TrackerLanguage.UsePublicSteamTranslations && _requestsByLanguage.Add(language))
        {
            try
            {
                var entries = await ReadPublicTextAsync(language, _lifetime.Token);
                if (_disposed || IsSignedIn || TrackerLanguage.Code != language) return;
                bool changed = false;
                foreach (var row in rows)
                {
                    var source = row.Definition;
                    if (!entries.TryGetValue(source.Id, out var official)) continue;
                    var localized = source with
                    {
                        Title = string.Equals(official.Id, official.Title, StringComparison.OrdinalIgnoreCase) ? source.Title : official.Title,
                        Description = string.IsNullOrWhiteSpace(official.Description) ? source.Description : official.Description,
                        IconUrl = string.IsNullOrWhiteSpace(official.IconUrl) ? source.IconUrl : official.IconUrl,
                        IsUnlocked = null, UnlockedAt = null
                    };
                    if (source == localized) continue;
                    _definitions[source.Id] = localized;
                    changed = true;
                }
                if (changed)
                {
                    rows = GetBrowserRows();
                    AchievementsChanged?.Invoke();
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
            finally { _requestsByLanguage.Remove(language); }
        }
        if (TrackerLanguage.Code == language) await LoadCatalogIconsAsync(rows);
    }

    private async Task<Dictionary<string, PublicText>> ReadPublicTextAsync(string language, CancellationToken token)
    {
        string directory = Path.Combine(Path.GetDirectoryName(_accountPath)!, "SteamCache", "catalogs");
        string path = Path.Combine(directory, $"{_appId}-{language}.json");
        var entries = new Dictionary<string, PublicText>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var file = new FileInfo(path);
            if (file is { Exists: true, Length: > 0 and <= 8388608 })
            {
                var cached = JsonSerializer.Deserialize<PublicText[]>(await File.ReadAllBytesAsync(path, token));
                if (cached is { Length: > 0 and <= 20000 } && cached.All(x => x is
                    { Id.Length: > 0 and <= 160, Title.Length: > 0 and <= 2000, Description.Length: <= 20000, IconUrl.Length: <= 2048 }))
                {
                    foreach (var item in cached) entries.TryAdd(item.Id, item);
                    if (DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromDays(7)) return entries;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        if (language != TrackerLanguage.Code || IsSignedIn) return entries;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var catalog = await SteamCommunityAchievementCatalog.LoadAsync(_http, _appId, timeout.Token);
            var fresh = catalog.Select(a => new PublicText(a.Id, a.Title, a.Description, a.IconUrl)).ToArray();
            entries = fresh.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(directory);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(fresh), token);
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception e) when (e is SteamCommunityException or HttpRequestException or IOException or UnauthorizedAccessException ||
            e is OperationCanceledException && !token.IsCancellationRequested) { /* The package and local translator remain available. */ }
        return entries;
    }
}
