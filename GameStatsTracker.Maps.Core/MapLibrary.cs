namespace GameStatsTracker.Maps.Core;

public sealed record InstalledMap(string Path, MapProject Project);

/// <summary>Game-scoped local library. Import replaces only the exact game/map identity.</summary>
public sealed class MapLibrary(string directory)
{
    public IReadOnlyList<InstalledMap> List(string gameId, Action<string>? error = null)
    {
        if (!Directory.Exists(directory)) return [];
        var result = new List<InstalledMap>();
        foreach (string path in Directory.EnumerateFiles(directory, "*.gstmap"))
        {
            try
            {
                var project = MapPackage.Load(path);
                if (project.Document.GameId == gameId) result.Add(new(path, project));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { error?.Invoke($"{System.IO.Path.GetFileName(path)}: {ex.Message}"); }
        }
        return result.OrderBy(p => p.Project.Document.Title, StringComparer.Ordinal).ToArray();
    }

    public InstalledMap Import(string source, string gameId)
    {
        var project = MapPackage.Load(source);
        if (project.Document.GameId != gameId) throw new InvalidDataException("Эта карта относится к другой игре.");
        Directory.CreateDirectory(directory);
        // IDs validated before composing a path. Identity is not inferred from the incoming filename.
        string identity = System.Text.Json.JsonSerializer.Serialize(new[] { project.Document.GameId, project.Document.MapId });
        string name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
        string path = System.IO.Path.Combine(directory, name + ".gstmap");
        MapPackage.Save(path, project);
        return new(path, project);
    }
}
