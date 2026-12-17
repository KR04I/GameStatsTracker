using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.DevTools;

public sealed class AchievementGuideStore(string directory)
{
    public string GetPath(int appId) => Path.Combine(directory, appId + ".json");
    public AchievementGuideDocument Read(int appId)
    {
        string path = GetPath(appId);
        if (!File.Exists(path)) return new(appId, new Dictionary<string, string>(StringComparer.Ordinal));
        var document = JsonSerializer.Deserialize<AchievementGuideDocument>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (document is null || document.AppId != appId || document.Achievements is null || document.MissionLinks is null)
            throw new InvalidDataException("Некорректный файл руководств. Сохранение отменено.");
        AchievementGuideCatalog.ValidateStatistics(document);
        return document;
    }
    public void Save(int appId, string achievementId, string text, string[]? missionIds = null,
        AchievementStatisticBinding? statistic = null, bool updateStatistic = false)
    {
        if (appId <= 0 || string.IsNullOrWhiteSpace(achievementId)) throw new ArgumentException("Не выбрано достижение.");
        // Re-read before each write to preserve descriptions edited elsewhere.
        var document = Read(appId);
        document.Achievements[achievementId] = text;
        if (missionIds is not null) document.MissionLinks[achievementId] = missionIds;
        if (updateStatistic)
        {
            if (statistic is null) document.StatisticLinks.Remove(achievementId);
            else document.StatisticLinks[achievementId] = statistic;
        }
        AchievementGuideCatalog.ValidateStatistics(document);
        Directory.CreateDirectory(directory);
        string path = GetPath(appId), temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(document, new JsonSerializerOptions
        { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(temporary, path, true);
    }
    public static string? FindWorkspace()
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "GameStatsTracker.slnx"))) return directory.FullName;
        return null;
    }
}
