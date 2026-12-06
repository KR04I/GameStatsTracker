using GameStatsTracker.Core.Models.Games;

namespace GameStatsTracker.Games.Gta3De;

public static class Gta3DeGameDefinition
{
    public static GameDefinition Instance { get; } =
        new(
            Id: "gta3-definitive-edition",
            DisplayName: "Grand Theft Auto III",
            Subtitle: "Definitive Edition",
            CoverImagePath: null);
}
