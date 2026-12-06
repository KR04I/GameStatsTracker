namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record ExperimentalMoneyResult(
    string FullPath,
    int FileSize,
    int FirstOffset,
    int FirstValue,
    int SecondOffset,
    int SecondValue)
{
    public bool ValuesMatch => FirstValue == SecondValue;
}
