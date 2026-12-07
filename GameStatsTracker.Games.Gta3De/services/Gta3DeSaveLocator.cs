namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>
/// Локатор файлов сохранения GTA III Definitive Edition.
/// Логика повторяет консольный вариант из GameStatsTracker.Cli,
/// но размещена в общем проекте, чтобы её использовал и GUI.
/// </summary>
public sealed class Gta3DeSaveLocator
{
    private const string GameFolder =
        "Rockstar Games";

    private const string DefinitiveEditionFolder =
        "GTA III Definitive Edition";

    private const string ProfilesFolder =
        "Profiles";

    private readonly Action<string>? _log;

    public Gta3DeSaveLocator(Action<string>? log = null)
    {
        _log = log;
    }

    public string FindLatestSave()
    {
        List<string> saves = [.. FindAllSavesByNewest()];

        if (saves.Count == 0)
        {
            Log($"Сохранения GTA III DE не найдены: {GetProfilesPath()}");
            throw new FileNotFoundException(
                "Сохранения GTA III DE не найдены.",
                GetProfilesPath());
        }

        Log($"Найдено сохранений: {saves.Count}. Последнее: {saves[0]}");

        return saves[0];
    }

    public IReadOnlyList<string> FindAllSavesByNewest()
    {
        string profilesPath = GetProfilesPath();

        if (!Directory.Exists(profilesPath))
        {
            Log($"Папка профилей не найдена: {profilesPath}");
            return Array.Empty<string>();
        }

        return Directory
            .EnumerateDirectories(profilesPath)
            .SelectMany(profileDirectory =>
                Directory.EnumerateFiles(
                    profileDirectory,
                    "GTA3sf*.sav",
                    SearchOption.TopDirectoryOnly))
            .Select(path => new FileInfo(path))
            .Where(file => file.Exists && file.Length > 0)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(file => file.FullName)
            .ToArray();
    }

    private static string GetProfilesPath()
    {
        string documentsPath =
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments);

        return Path.Combine(
            documentsPath,
            GameFolder,
            DefinitiveEditionFolder,
            ProfilesFolder);
    }

    private void Log(string message)
    {
        _log?.Invoke(message);
    }
}
