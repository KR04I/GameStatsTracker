namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record MissionDefinition(string Id, string Category, string Contact, string Title,
    string EnglishTitle, string? Symbol, int? RuntimeOffset, string Note = "", int Required = 1);

public sealed record MissionProgress(MissionDefinition Definition, int? Value)
{
    public bool? IsCompleted => Value is { } value ? value >= Definition.Required : null;
}

public sealed record MissionSnapshot(string Source, string SessionId, IReadOnlyList<MissionProgress> Missions);
