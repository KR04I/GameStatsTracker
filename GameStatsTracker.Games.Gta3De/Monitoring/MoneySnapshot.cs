namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed record MoneySnapshot(
    string FullPath,
    int FileSize,
    int FirstOffset,
    int SecondOffset,
    int Value,
    DateTime ReadAtUtc);
