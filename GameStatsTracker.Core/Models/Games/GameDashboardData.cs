namespace GameStatsTracker.Core.Models.Games;

public sealed record GameDashboardData(
    GameDefinition Game,
    IReadOnlyList<GameStat> Statistics);
