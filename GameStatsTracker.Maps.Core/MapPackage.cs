using System.IO.Compression;
using System.Text.Json;

namespace GameStatsTracker.Maps.Core;

/// <summary>Local, data-only archive. Entries are never extracted to paths supplied by the archive.</summary>
public static class MapPackage
{
    public const int MaxAssetBytes = 32 * 1024 * 1024;
    public const long MaxTotalBytes = 256 * 1024 * 1024;
    private const int MaxJsonBytes = 8 * 1024 * 1024;

    public static MapProject Load(string path)
    {
        if (new FileInfo(path).Length > MaxTotalBytes) throw new InvalidDataException("Пакет карты слишком большой.");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count is < 2 or > 2000) throw new InvalidDataException("Некорректное число файлов пакета.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        MapDocument? document = null;
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            bool json = entry.FullName == "map.json";
            if (!names.Add(entry.FullName) || (!json && !MapValidation.IsAssetPath(entry.FullName)) ||
                entry.Length <= 0 || entry.Length > (json ? MaxJsonBytes : MaxAssetBytes) ||
                (total += entry.Length) > MaxTotalBytes)
                throw new InvalidDataException("Недопустимый путь, дубликат или размер файла пакета.");
            using var input = entry.Open();
            byte[] data = new byte[checked((int)entry.Length)];
            input.ReadExactly(data);
            if (input.ReadByte() != -1) throw new InvalidDataException("Размер ресурса не соответствует архиву.");
            if (json)
            {
                try { document = JsonSerializer.Deserialize<MapDocument>(data, MapJson.Options); }
                catch (JsonException ex) { throw new InvalidDataException("Некорректный map.json.", ex); }
            }
            else assets.Add(entry.FullName, data);
        }
        var project = new MapProject(document ?? throw new InvalidDataException("Нет map.json."), assets);
        MapValidation.Validate(project);
        return project;
    }

    public static void Save(string path, MapProject project)
    {
        MapValidation.Validate(project);
        // Export only referenced resources; deleted screenshots don't accumulate in published maps.
        var used = project.Document.Markers.SelectMany(m => m.Screenshots)
            .Concat(project.Document.AchievementGuides.SelectMany(g => g.Screenshots))
            .Concat(project.Document.AchievementGuides.Select(g => g.Icon).OfType<string>())
            .Concat(project.Document.Markers.Select(m => m.Icon).OfType<string>())
            .Concat(project.Document.ImageLayers.Select(l => l.Asset))
            .Append(project.Document.BaseImage).Distinct(StringComparer.Ordinal).ToArray();
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(project.Document, MapJson.Options);
        if (json.Length > MaxJsonBytes || used.Length >= 2000 || used.Sum(p => (long)project.GetAsset(p).Length) + json.Length > MaxTotalBytes ||
            used.Any(p => project.GetAsset(p).Length is <= 0 or > MaxAssetBytes))
            throw new InvalidDataException("Превышены ограничения размера карты.");
        string full = Path.GetFullPath(path);
        string temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Write(zip, "map.json", json);
                foreach (string asset in used) Write(zip, asset, project.GetAsset(asset));
            }
            File.Move(temporary, full, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void Write(ZipArchive zip, string name, byte[] data)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        entry.Write(data);
    }
}
