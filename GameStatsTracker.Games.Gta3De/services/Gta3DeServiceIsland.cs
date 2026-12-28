namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>Shared mission and statistics fields. Offsets are DE global indices before the live header.</summary>
internal sealed record Gta3DeServiceIsland(string Id, string Title, string Prefix, int PoliceOffset, int FireOffset)
{
    public string PoliceSymbol => $"IMPORT.{Prefix}_COPCAR_KILLS";
    public string FireSymbol => $"IMPORT.{Prefix}_FIRES_EXTING";

    public static IReadOnlyList<Gta3DeServiceIsland> All { get; } =
    [
        new("portland", "Портленд", "IND", 4364, 4396),
        new("staunton", "Стонтон-Айленд", "COM", 4368, 4400),
        new("shoreside", "Шорсайд-Вейл", "SUB", 4372, 4404)
    ];
}
