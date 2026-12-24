using System.Text.Json;
using System.Text.RegularExpressions;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Packages;

// Shared by the feed builder and Desktop. Announcements need no project, assets or package.
public sealed record ReleaseEntry(string Module, string GameId, string Title, string Edition, string Status)
{
    public bool AvailableIn(PackageChannel channel) => channel switch
    {
        PackageChannel.Development => true,
        PackageChannel.ClosedBeta => Status is "released" or "testing",
        PackageChannel.Stable => Status == "released",
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    public static ReleaseEntry[] Load()
    {
        using var stream = typeof(ReleaseEntry).Assembly.GetManifestResourceStream("GST.releases.json")
            ?? throw new InvalidDataException("Отсутствует список выпускаемых игр.");
        var entries = JsonSerializer.Deserialize<ReleaseEntry[]>(stream, GameProject.Json)
            ?? throw new InvalidDataException("Пустой список выпускаемых игр.");
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>();
        foreach (var entry in entries)
        {
            if (entry is null || !Regex.IsMatch(entry.Module ?? "", @"\A[a-zA-Z0-9_-]+\z") ||
                !modules.Add(entry.Module!) || !ids.Add(entry.GameId) || string.IsNullOrWhiteSpace(entry.Title) ||
                entry.Edition is null || entry.Status is not ("released" or "testing" or "inDevelopment"))
                throw new InvalidDataException("Проверьте ID, модуль и статус игры в Modules/releases.json.");
            GameProject.CheckIdentity(entry.GameId, "1.0.0");
        }
        return entries;
    }
}
