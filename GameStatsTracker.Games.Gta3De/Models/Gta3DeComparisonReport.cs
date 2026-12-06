using GameStatsTracker.Core.Models;

namespace GameStatsTracker.Games.Gta3De.Models;

public sealed record Gta3DeComparisonReport(
    string BeforePath,
    string AfterPath,
    SaveComparisonResult RawComparison,
    IReadOnlyList<MoneyCandidateChange> MoneyChanges);
