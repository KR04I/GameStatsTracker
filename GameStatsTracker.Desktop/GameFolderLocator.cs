using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Text.Json;
using System.Threading;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop;

/// <summary>Search and manual selection use the same rules supplied by the verified module.</summary>
public sealed class GameFolderLocator(GameFolderProfile profile, int? steamId, string userDirectory)
{
    private readonly string _settings = Path.Combine(userDirectory, "game-folders.json");
    public string Executable => profile.Executable;
    public string SavesHint => profile.SavePattern + (profile.HasProfiles ? " · папка профилей или отдельный профиль" : "");

    internal static bool PathError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        SecurityException or ArgumentException or NotSupportedException;

    internal static string? LocalPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            string path = value.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path)) return null;
            if (OperatingSystem.IsWindows() && (path.Length < 3 || !char.IsAsciiLetter(path[0]) ||
                path[1] != ':' || path.AsSpan(2).Contains(':') || new DriveInfo(path[..3]).DriveType == DriveType.Network)) return null;
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception e) when (PathError(e)) { return null; }
    }

    private string? InstallationError(string? root)
    {
        if (root is null || !Directory.Exists(root)) return "Укажите полный путь к доступной локальной папке игры.";
        try
        {
            string exe = Path.Combine(root, profile.Executable);
            if (!File.Exists(exe)) return $"Не найден {profile.Executable}. Выберите корневую папку игры.";
            // Read the image header only. Never start the game or load code from this path.
            using var file = File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new PEReader(file);
            if (reader.PEHeaders.PEHeader is null || reader.PEHeaders.IsDll) return "Неверный исполняемый файл игры.";
            foreach (string relative in profile.RequiredFiles)
            {
                var asset = new FileInfo(Path.Combine(root, relative));
                if (!asset.Exists || asset.Length == 0) return $"Проверьте папку и издание игры: отсутствует или пуст файл {relative}.";
            }
            return null;
        }
        catch (BadImageFormatException) { return $"Файл {profile.Executable} не является исполняемым файлом Windows."; }
        catch (Exception e) when (PathError(e)) { return "Не удалось прочитать файлы игры. Проверьте доступ к папке."; }
    }

    private bool HasSaves(string? folder, CancellationToken token = default)
    {
        if (folder is null || !Directory.Exists(folder)) return false;
        try
        {
            var candidates = new DirectoryInfo(folder).EnumerateFiles(profile.SavePattern, new EnumerationOptions
            {
                RecurseSubdirectories = profile.HasProfiles, MaxRecursionDepth = 1,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive
            });
            foreach (var file in candidates)
            {
                token.ThrowIfCancellationRequested();
                try { if (file.Length > 0 && profile.IsSave(file.FullName)) return true; }
                catch (Exception e) when (e is InvalidDataException || PathError(e)) { /* Try another slot. */ }
            }
            return false;
        }
        catch (Exception e) when (PathError(e)) { return false; }
    }

    private GameFolders? ReadSettings()
    {
        try
        {
            if (new FileInfo(_settings) is not { Exists: true, Length: > 0 and <= 65536 }) return null;
            return JsonSerializer.Deserialize<GameFolders>(File.ReadAllText(_settings));
        }
        catch (Exception e) when (e is JsonException || PathError(e)) { return null; }
    }

    private IEnumerable<string> SaveCandidates(string? installation, IEnumerable<string> documents)
    {
        foreach (string folder in documents)
            if (LocalPath(folder) is { } root) yield return Path.Combine(root, profile.DocumentsSubfolder);
        if (installation is null) yield break;
        foreach (var relative in profile.LocalSaveFolders) yield return Path.Combine(installation, relative);
        yield return installation;
    }

    // Only explicit choices are persisted. Disconnected drives and moved installs are checked on every open.
    public GameFolders Find(CancellationToken token) => Find(
        WindowsGameLocations.Installations(profile, steamId), WindowsGameLocations.Documents(), token);

    public GameFolders Find(IEnumerable<string> installations, IEnumerable<string> documents,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var saved = ReadSettings();
        string? installation = null;
        foreach (var candidate in installations.Prepend(saved?.Installation).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var path = LocalPath(candidate);
            if (InstallationError(path) is null) { installation = path; break; }
        }
        foreach (var candidate in SaveCandidates(installation, documents).Prepend(saved?.Saves).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var path = LocalPath(candidate);
            if (HasSaves(path, token)) return new(installation, path);
        }
        return new(installation, null);
    }

    public void Save(GameFolders selection)
    {
        var installation = LocalPath(selection.Installation);
        var saves = LocalPath(selection.Saves);
        if (!string.IsNullOrWhiteSpace(selection.Installation) && InstallationError(installation) is { } error)
            throw new InvalidDataException(error);
        if (!string.IsNullOrWhiteSpace(selection.Saves) && !HasSaves(saves))
            throw new InvalidDataException($"Не найдены поддерживаемые сохранения {profile.SavePattern}. Проверьте папку или оставьте поле пустым для автопоиска.");
        if (installation is null && saves is null)
            throw new InvalidDataException("Выберите папку игры или сохранений.");

        Directory.CreateDirectory(userDirectory);
        string temporary = _settings + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new GameFolders(installation, saves)));
            File.Move(temporary, _settings, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public void Reset()
    {
        try { File.Delete(_settings); }
        catch (DirectoryNotFoundException) { /* No choices have been saved for this game yet. */ }
    }
}
