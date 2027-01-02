namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record MissionDefinition(string Id, string Category, string Contact, string Title,
    string EnglishTitle, string? Symbol, int? RuntimeOffset, string Note = "", int Required = 1);

public sealed record MissionProgress(MissionDefinition Definition, int? Value)
{
    public bool? IsCompleted => Value is { } value ? value >= Definition.Required : null;
}

public sealed record MissionSnapshot(string Source, string SessionId, IReadOnlyList<MissionProgress> Missions)
{
    // Bit i selects the alternate spawn of rampage i+1 following a failed attempt.
    public int AlternateRampages { get; init; }

    // Preserve partial counters alongside the binary completion flags in the same game snapshot.
    public IEnumerable<KeyValuePair<string, decimal?>> Counters => Missions
        .Where(m => m.Definition.Required > 1)
        .Select(m => KeyValuePair.Create("mission:" + m.Definition.Id, (decimal?)m.Value));
}
