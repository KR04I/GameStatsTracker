namespace GameStatsTracker.Maps.Core;

/// <summary>Maps belonging to one tracker project or one installed package version.</summary>
public sealed class BundledMapCatalog(string applicationDirectory)
{
    public const string FolderName = "BundledMaps";

    private readonly MapLibrary _library = new(Path.Combine(applicationDirectory, FolderName));

    public IReadOnlyList<InstalledMap> List(string gameId, Action<string>? error = null) => _library.List(gameId, error);

    public InstalledMap Publish(MapProject project)
    {
        MapValidation.Validate(project);
        string directory = Path.Combine(applicationDirectory, FolderName);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, project.Document.GameId + "--" + project.Document.MapId + ".gstmap");
        MapPackage.Save(path, project);
        return new(path, project);
    }
}
