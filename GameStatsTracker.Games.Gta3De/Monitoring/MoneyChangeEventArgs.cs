namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed class MoneyChangedEventArgs : EventArgs
{
    public MoneyChangedEventArgs(
        MoneySnapshot previous,
        MoneySnapshot current)
    {
        Previous = previous;
        Current = current;
    }

    public MoneySnapshot Previous { get; }

    public MoneySnapshot Current { get; }

    public int Difference =>
        Current.Value - Previous.Value;
}
