namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record MoneyCandidateChange(
    int FirstOffset,
    int SecondOffset,
    int FirstValue,
    int SecondValue)
{
    public int Distance =>
        SecondOffset - FirstOffset;

    public int Difference =>
        SecondValue - FirstValue;
}
