using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Maps.Core;
using System.Linq;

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
        AchievementGuideCatalog.ValidateMedia(document);
        return document;
    }
    public void Save(int appId, string achievementId, string text, string[]? missionIds = null,
        AchievementStatisticBinding? statistic = null, bool updateStatistic = false,
        string[]? screenshots = null, SteamAchievement? definition = null)
    {
        if (appId <= 0 || string.IsNullOrWhiteSpace(achievementId)) throw new ArgumentException("Не выбрано достижение.");
        // Re-read before each write to preserve descriptions edited elsewhere.
        var document = Read(appId);
        document.Achievements[achievementId] = text;
        if (missionIds is not null) document.MissionLinks[achievementId] = missionIds;
        if (screenshots is not null) document.Screenshots[achievementId] = screenshots;
        if (definition is not null) document.Definitions[achievementId] = definition with { IsUnlocked = null, UnlockedAt = null };
        if (updateStatistic)
        {
            if (statistic is null) document.StatisticLinks.Remove(achievementId);
            else document.StatisticLinks[achievementId] = statistic;
        }
        AchievementGuideCatalog.ValidateStatistics(document);
        AchievementGuideCatalog.ValidateMedia(document);
        Directory.CreateDirectory(directory);
        string path = GetPath(appId), temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(document, new JsonSerializerOptions
        { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(temporary, path, true);
    }
    public string ImportScreenshot(string source)
    {
        if (new FileInfo(source).Length > GameStatsTracker.Maps.Core.MapPackage.MaxAssetBytes)
            throw new InvalidDataException("Скриншот превышает 32 МиБ.");
        var bytes = File.ReadAllBytes(source);
        using var bitmap = GameStatsTracker.Maps.Avalonia.LocalImages.Decode(bytes);
        string path = "images/" + Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant();
        if (!AchievementGuideCatalog.IsScreenshotPath(path)) throw new InvalidDataException("Неподдерживаемое изображение.");
        Directory.CreateDirectory(Path.Combine(directory, "images"));
        File.WriteAllBytes(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar)), bytes);
        return path;
    }
    public void SaveDefinitions(int appId, IEnumerable<SteamAchievement> definitions)
    {
        var document = Read(appId);
        foreach (var definition in definitions)
            document.Definitions[definition.Id] = definition with { IsUnlocked = null, UnlockedAt = null };
        AchievementGuideCatalog.ValidateMedia(document);
        Directory.CreateDirectory(directory);
        string path = GetPath(appId), temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(document, new JsonSerializerOptions
        { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(temporary, path, true);
    }
    // One-way migration from the old source-tree format. Never writes to Desktop assets.
    public static void ImportInto(MapProject project, string path)
    {
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new InvalidDataException("Каталог слишком большой.");
        var doc = JsonSerializer.Deserialize<AchievementGuideDocument>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Пустой каталог.");
        if (doc.AppId <= 0 || doc.Achievements is null || doc.MissionLinks is null) throw new InvalidDataException("Некорректный каталог.");
        int? expected = project.Document.GameId switch { "gta3-de" => 1546970, "bioshock-legacy" => 409710, _ => null };
        if (expected is not null && expected != doc.AppId) throw new InvalidDataException("Руководства относятся к другой игре.");
        AchievementGuideCatalog.ValidateStatistics(doc); AchievementGuideCatalog.ValidateMedia(doc);
        T? Find<T>(System.Collections.Generic.Dictionary<string, T> values, string id) =>
            values.TryGetValue(id, out var exact) ? exact : values.FirstOrDefault(p => string.Equals(p.Key, id, StringComparison.OrdinalIgnoreCase)).Value;
        var imported = new System.Collections.Generic.Dictionary<string, string>();
        string ImportImage(string relative)
        {
            if (!AchievementGuideCatalog.IsScreenshotPath(relative)) throw new InvalidDataException("Недопустимый путь изображения.");
            if (imported.TryGetValue(relative, out var cached)) return cached;
            string source = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, relative.Replace('/', Path.DirectorySeparatorChar));
            if (new FileInfo(source).Length > MapPackage.MaxAssetBytes) throw new InvalidDataException("Изображение превышает 32 МиБ.");
            byte[] data = File.ReadAllBytes(source); ImageAsset.Validate(data);
            string asset = "assets/" + Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant();
            project.AddAsset(asset, data); imported.Add(relative, asset); return asset;
        }
        foreach (string id in doc.Definitions.Keys.Concat(doc.Achievements.Keys).Concat(doc.MissionLinks.Keys).Concat(doc.Screenshots.Keys).Concat(doc.StatisticLinks.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var definition = Find(doc.Definitions, id);
            var guide = project.Document.AchievementGuides.FirstOrDefault(g => g.AppId == doc.AppId && string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
            if (guide is null) project.Document.AchievementGuides.Add(guide = new() { AppId = doc.AppId, Id = id });
            guide.Title = definition?.Title ?? guide.Title;
            if (string.IsNullOrWhiteSpace(guide.Title)) guide.Title = id;
            guide.Description = definition?.Description ?? guide.Description;
            guide.Guide = Find(doc.Achievements, id) ?? guide.Guide;
            guide.MissionIds = (Find(doc.MissionLinks, id) ?? guide.MissionIds.ToArray()).ToList();
            guide.Statistic = Find(doc.StatisticLinks, id) ?? guide.Statistic;
            guide.Screenshots = (Find(doc.Screenshots, id) ?? []).Select(ImportImage).ToList();
        }
    }
}
