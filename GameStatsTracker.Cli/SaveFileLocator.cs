namespace GameStatsTracker.Cli;

internal sealed class SaveFileLocator
{
    private const string GameFolder =
        "Rockstar Games";

    private const string DefinitiveEditionFolder =
        "GTA III Definitive Edition";

    private const string ProfilesFolder =
        "Profiles";

    public string FindLatestSave()
    {
        string documentsPath =
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments);

        if (string.IsNullOrWhiteSpace(documentsPath))
        {
            throw new DirectoryNotFoundException(
                "Не удалось определить папку «Документы».");
        }

        string profilesPath = Path.Combine(
            documentsPath,
            GameFolder,
            DefinitiveEditionFolder,
            ProfilesFolder);

        if (!Directory.Exists(profilesPath))
        {
            throw new DirectoryNotFoundException(
                $"Папка профилей не найдена: {profilesPath}");
        }

        FileInfo[] saves =
            Directory
                .EnumerateDirectories(profilesPath)
                .SelectMany(profileDirectory =>
                    Directory.EnumerateFiles(
                        profileDirectory,
                        "GTA3sf*.sav",
                        SearchOption.TopDirectoryOnly))
                .Select(path => new FileInfo(path))
                .Where(file => file.Exists && file.Length > 0)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToArray();

        if (saves.Length == 0)
        {
            throw new FileNotFoundException(
                "Сохранения GTA III DE не найдены.",
                profilesPath);
        }

        return saves[0].FullName;
    }

    public IReadOnlyList<string> FindAllSaves()
    {
        string documentsPath =
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments);

        string profilesPath = Path.Combine(
            documentsPath,
            GameFolder,
            DefinitiveEditionFolder,
            ProfilesFolder);

        if (!Directory.Exists(profilesPath))
        {
            return Array.Empty<string>();
        }

        return Directory
            .EnumerateDirectories(profilesPath)
            .SelectMany(profileDirectory =>
                Directory.EnumerateFiles(
                    profileDirectory,
                    "GTA3sf*.sav",
                    SearchOption.TopDirectoryOnly))
            .OrderBy(path => path)
            .ToArray();
    }
}
