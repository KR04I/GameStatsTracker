namespace GameStatsTracker.Core.Models;

public sealed record SaveFileInfo(
    string FullPath,
    int SizeBytes,
    string Sha256,
    string HeaderHex);