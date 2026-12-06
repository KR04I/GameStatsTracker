namespace GameStatsTracker.Core.Models.Games;

public sealed record GameDefinition(
    string Id,
    string DisplayName,
    string Subtitle,
    string? CoverImagePath);
