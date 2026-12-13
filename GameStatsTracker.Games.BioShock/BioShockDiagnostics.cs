using System.Diagnostics;
using System.Security.Cryptography;

namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockSaveInfo(string Path, long Length, DateTime LastWriteTimeUtc, BioShockSaveMetadata Metadata);

public static class BioShockDiagnostics
{
    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName(BioShockGame.ProcessName);
        try { return processes.Length > 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    public static BioShockSaveInfo? ReadLatestSave(string? directory = null)
    {
        directory ??= BioShockGame.SaveDirectory;
        if (!Directory.Exists(directory)) return null;
        var file = new DirectoryInfo(directory).EnumerateFiles("*.bsb")
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).FirstOrDefault();
        if (file is null) return null;
        long length = file.Length;
        DateTime writeTime = file.LastWriteTimeUtc;
        var metadata = BioShockSaveReader.ReadFile(file.FullName);
        file.Refresh();
        if (!file.Exists || file.Length != length || file.LastWriteTimeUtc != writeTime)
            throw new IOException("Сохранение изменилось во время чтения. Ожидание следующего обновления.");
        return new(file.FullName, length, writeTime, metadata);
    }

    public static string InspectExecutable(string path)
    {
        using var file = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(file));
        return $"EXE: {path}\nSHA-256: {hash}\n" +
            (hash == BioShockGame.InspectedExecutableSha256
                ? "Совпадает с исследованным EXE Steam build 27327739."
                : "Другой EXE. Совместимость не установлена.") +
            "\nLive-layout пока не подтверждён. Адреса старых версий не используются.";
    }
}
