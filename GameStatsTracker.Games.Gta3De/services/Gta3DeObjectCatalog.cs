using GameStatsTracker.Core.Statistics;

namespace GameStatsTracker.Games.Gta3De.Services;

public static class Gta3DeObjectCatalog
{
    public const string GameId = "gta3-de";
    public static GameObjectCatalog Create() => new(GameId, 1,
        Enumerable.Range(1, 100).Select(n => new GameObjectDefinition("hidden-package",
             n.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Спрятанный пакет №{n}"))
            .Concat(Gta3DeMissionCatalog.All.Select(m => new GameObjectDefinition("mission", m.Id,
                $"{m.Contact} — {m.Title}")))
            .Concat(Gta3DeMissionCatalog.All.Where(m => m.Category.Contains("миссии", StringComparison.OrdinalIgnoreCase))
                .GroupBy(m => m.Contact).Select(g => new GameObjectDefinition("mission-group", g.First().Id, $"Все миссии: {g.Key}")
                {
                    Members = g.Select(m => new GameObjectDefinition("mission", m.Id, m.Title)).ToArray()
                })).ToArray());
}
