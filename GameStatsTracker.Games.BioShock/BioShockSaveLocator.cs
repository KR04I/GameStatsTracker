using System.Diagnostics;


namespace GameStatsTracker.Games.BioShock;

public sealed record BioShockSaveInfo(string Path, long Length, DateTime LastWriteTimeUtc, BioShockSaveMetadata Metadata);

public static class BioShockSaveLocator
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
        var file = new DirectoryInfo(directory).EnumerateFiles(BioShockGame.SavePattern)
            .Where(f => f.Length > 0 && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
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
}
