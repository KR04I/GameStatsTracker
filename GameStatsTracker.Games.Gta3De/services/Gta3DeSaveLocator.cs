using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>
/// Локатор файлов сохранения GTA III Definitive Edition.
/// Логика повторяет консольный вариант из GameStatsTracker.Cli,
/// но размещена в общем проекте, чтобы её использовал и GUI.
/// </summary>
public sealed class Gta3DeSaveLocator
{
    public const string DocumentsSubfolder = "Rockstar Games/GTA III Definitive Edition/Profiles";
    public const string SavePattern = "GTA3sf*.sav";

    public static bool IsSupportedSave(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length is < 128 or > 16 * 1024 * 1024) return false;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        _ = Gta3DeSaveLayoutReader.Read(data);
        return true;
    }

    private readonly Action<string>? _log;
    private readonly string? _directory;

    public Gta3DeSaveLocator(Action<string>? log = null, string? directory = null)
    {
        _log = log;
        _directory = directory;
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

        // Support the Profiles root as well as a single profile selected by the user.
        return Directory.EnumerateFiles(profilesPath, SavePattern, new EnumerationOptions
            {
                RecurseSubdirectories = true, MaxRecursionDepth = 1,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive
            })
            .Select(path => new FileInfo(path))
            .Where(file => file.Exists && file.Length > 0)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(file => file.FullName)
            .ToArray();
    }

    private string GetProfilesPath() => _directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), DocumentsSubfolder);

    private void Log(string message)
    {
        _log?.Invoke(message);
    }
}
