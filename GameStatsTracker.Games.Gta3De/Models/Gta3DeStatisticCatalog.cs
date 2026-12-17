using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Models;

/// <summary>Stable IDs shared by the statistics reader and developer achievement editor.</summary>
public static class Gta3DeStatisticCatalog
{
    public static IReadOnlyList<DetailedStatistic> All { get; } = Gta3DeDetailedStatisticsReader.Empty("").Rows
        .Where(r => r.Id is not ("weapon-kills" or "medic-completed")).ToArray();
}
