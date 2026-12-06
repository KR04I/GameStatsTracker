namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record MoneyCandidate(
    int Value,
    int FirstOffset,
    int SecondOffset)
{
    public int Distance =>
        SecondOffset - FirstOffset;
}
