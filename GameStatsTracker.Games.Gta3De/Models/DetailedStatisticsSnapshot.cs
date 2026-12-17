namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record DetailedStatistic(string Id, string Name, decimal? Value, string? Note = null, bool Percent = false);

public sealed record DetailedStatisticsSnapshot(string Source, bool IsLive, IReadOnlyList<DetailedStatistic> Rows);
