using GameStatsTracker.Core.Models;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Services;

public sealed class Gta3DeComparisonService
{
    private readonly SaveComparer _saveComparer;
    private readonly MoneyCandidateChangeScanner
        _moneyChangeScanner;

    public Gta3DeComparisonService(
        SaveFileReader reader)
    {
        _saveComparer = new SaveComparer(reader);

        _moneyChangeScanner =
            new MoneyCandidateChangeScanner(reader);
    }

    public Gta3DeComparisonReport Compare(
        string beforePath,
        string afterPath)
    {
        SaveComparisonResult rawComparison =
            _saveComparer.Compare(
                beforePath,
                afterPath);

        IReadOnlyList<MoneyCandidateChange>
            moneyChanges =
                _moneyChangeScanner.FindChanges(
                    beforePath,
                    afterPath);

        return new Gta3DeComparisonReport(
            BeforePath: Path.GetFullPath(beforePath),
            AfterPath: Path.GetFullPath(afterPath),
            RawComparison: rawComparison,
            MoneyChanges: moneyChanges);
    }
}
