namespace GameStatsTracker.Core.Models.Games;

public sealed record GameStat(
    string Id,
    string DisplayName,
    string Value,
    string Description,
    string Icon);
