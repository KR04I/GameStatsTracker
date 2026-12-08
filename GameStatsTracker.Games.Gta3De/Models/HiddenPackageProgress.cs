namespace GameStatsTracker.Games.Gta3De.Models;

/// <summary>
/// A hidden package as it is created by the GTA III script. The number is the
/// stable ordinal in the script (there is no persistent pickup id in a save).
/// </summary>
public sealed record HiddenPackageProgress(
    int Number,
    float X,
    float Y,
    float Z,
    bool IsCollected);

public sealed record Gta3DeHiddenPackageSnapshot(
    string FullPath,
    DateTime LastWriteTimeUtc,
    int FileSize,
    int CollectedCount,
    int TotalCount,
    IReadOnlyList<HiddenPackageProgress> Packages,
    string Source,
    string? Error)
{
    public bool Success => Error is null;
}
