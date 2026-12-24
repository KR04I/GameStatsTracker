using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GameStatsTracker.SDK;
using Microsoft.Win32;

namespace GameStatsTracker.Desktop;

/// <summary>Check known locations only, without a recursive scan of users' disks.</summary>
public static class WindowsGameLocations
{
    public static IEnumerable<string> Documents()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0) yield return Path.Combine(home, "Documents");
        foreach (var variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (GameFolderLocator.LocalPath(Environment.GetEnvironmentVariable(variable)) is { } cloud)
            {
                yield return Path.Combine(cloud, "Documents");
                yield return Path.Combine(cloud, "Документы");
            }
    }

    private static string? RegistryPath(string key, string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return GameFolderLocator.LocalPath(Registry.GetValue(key, name, null) as string); }
        catch (Exception e) when (GameFolderLocator.PathError(e)) { return null; }
    }

    private static IEnumerable<string> ProgramFolders()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            if (GameFolderLocator.LocalPath(Environment.GetFolderPath(folder)) is { } path) yield return path;
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch (Exception e) when (GameFolderLocator.PathError(e)) { drives = []; }
        foreach (var drive in drives)
        {
            bool local;
            try { local = drive.DriveType == DriveType.Fixed && drive.IsReady; }
            catch (Exception e) when (GameFolderLocator.PathError(e)) { continue; }
            if (local) yield return drive.RootDirectory.FullName;
        }
    }

    private static IEnumerable<string> SteamClients(IEnumerable<string> roots)
    {
        foreach (var path in new[] {
            RegistryPath(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
            RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath") })
            if (path is not null) yield return path;
        foreach (string root in roots)
        {
            yield return Path.Combine(root, "Steam");
            yield return Path.Combine(root, "SteamLibrary");
        }
    }

    // Steam uses quoted key/value lines in app manifests and both versions of libraryfolders.vdf.
    private static IEnumerable<(string Key, string Value)> Fields(string path)
    {
        string[] lines;
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= 2097152 }) yield break;
            lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (GameFolderLocator.PathError(e)) { yield break; }
        foreach (string line in lines)
        {
            var match = Regex.Match(line, "^\\s*\"([^\"]+)\"\\s+\"([^\"]+)\"", RegexOptions.NonBacktracking);
            if (match.Success) yield return (match.Groups[1].Value, match.Groups[2].Value.Replace(@"\\", @"\"));
        }
    }

    public static IEnumerable<string> SteamInstallations(IEnumerable<string> clients, int appId, string[] names)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string client in clients.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var libraries = Fields(Path.Combine(client, "steamapps", "libraryfolders.vdf"))
                .Where(f => f.Key.Equals("path", StringComparison.OrdinalIgnoreCase) || int.TryParse(f.Key, out _))
                .Select(f => f.Value).Prepend(client);
            foreach (string library in libraries)
            {
                if (GameFolderLocator.LocalPath(library) is not { } path || !visited.Add(path)) continue;
                string apps = Path.Combine(path, "steamapps");
                var fields = Fields(Path.Combine(apps, $"appmanifest_{appId}.acf")).ToArray();
                if (fields.Any(f => f.Key.Equals("appid", StringComparison.OrdinalIgnoreCase) && f.Value == appId.ToString()))
                {
                    string? dir = fields.FirstOrDefault(f => f.Key.Equals("installdir", StringComparison.OrdinalIgnoreCase)).Value;
                    if (dir is { Length: > 0 } and not ("." or "..") && dir.IndexOfAny(['/', '\\', ':', '\0']) < 0)
                        yield return Path.Combine(apps, "common", dir);
                }
                foreach (string name in names) yield return Path.Combine(apps, "common", name);
            }
        }
    }

    private static List<string> RunningGame(string executable)
    {
        var result = new List<string>();
        if (!OperatingSystem.IsWindows()) return result;
        Process[] processes;
        try { processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return result; }
        string suffix = Path.DirectorySeparatorChar + executable.Replace('/', Path.DirectorySeparatorChar);
        foreach (var process in processes)
        {
            using var current = process;
            try
            {
                if (current.MainModule?.FileName is { } path && path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    result.Add(path[..^suffix.Length]);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException || GameFolderLocator.PathError(e)) { }
        }
        return result;
    }

    public static IEnumerable<string> Installations(GameFolderProfile profile, int? steamId)
    {
        foreach (var path in RunningGame(profile.Executable)) yield return path;
        var roots = ProgramFolders().ToArray();
        if (steamId is > 0)
        {
            foreach (string hive in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node", @"HKEY_CURRENT_USER\SOFTWARE" })
                if (RegistryPath($@"{hive}\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {steamId}", "InstallLocation") is { } registered)
                    yield return registered;
            foreach (var path in SteamInstallations(SteamClients(roots), steamId.Value, profile.InstallNames)) yield return path;
        }
        foreach (string root in roots)
        foreach (string folder in new[] { "Games", "GOG Games", "Epic Games", "Rockstar Games", "" })
        foreach (string name in profile.InstallNames)
            yield return Path.Combine(root, folder, name);
    }
}
