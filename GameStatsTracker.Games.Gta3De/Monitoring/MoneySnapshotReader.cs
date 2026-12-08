using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Services;

namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed class MoneySnapshotReader
{
    private readonly StableSaveReader _stableReader;
    private readonly Gta3DeMoneyService _moneyService = new(new SaveFileReader());

    public MoneySnapshotReader(StableSaveReader stableReader)
    {
        _stableReader = stableReader;
    }

    public async Task<MoneySnapshot> ReadAsync(string path, CancellationToken cancellationToken)
    {
        byte[] data = await _stableReader.ReadStableAsync(path, cancellationToken);
        var values = _moneyService.Parse(data);
        return new MoneySnapshot(Path.GetFullPath(path), data.Length,
            values.MoneyOffset, values.HudMoneyOffset, values.Money, DateTime.UtcNow);
    }
}
