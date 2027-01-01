using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameStatsTracker.Core.Statistics;

namespace GameStatsTracker.Desktop.ViewModels;

public static class GtaIslandProgress
{
    // The SCM USJ flags are not numbered geographically. The first two groups match
    // the 12 mapped jump IDs, the remaining 8 belong to Shoreside Vale.
    private static readonly (string Stage, int[] Jumps, int[] Packages, int[] Rc)[] Islands =
    [
        ("portland", [1, 2, 3, 5, 6, 7, 10, 11], Enumerable.Range(1, 33).ToArray(), [1, 2]),
        ("staunton", [4, 12, 13, 14], Enumerable.Range(34, 36).ToArray(), [3]),
        ("shoreside", [8, 9, 15, 16, 17, 18, 19, 20], Enumerable.Range(70, 31).ToArray(), [4])
    ];

    public static IEnumerable<RouteProgress> Read(GameStateSnapshot? state)
    {
        int? Count(int[] numbers, string kind, string prefix)
        {
            if (state is not { GameId: "gta3-de", Availability: StatisticsAvailability.Ready }) return null;
            int completed = 0;
            foreach (int number in numbers)
            {
                var key = new GameObjectKey(kind, prefix + number.ToString(CultureInfo.InvariantCulture));
                if (!state.Objects.TryGetValue(key, out var status)) return null;
                if (status == GameObjectStatus.Completed) completed++;
                else if (status != GameObjectStatus.Available) return null;
            }
            return completed;
        }
        int? Progress(string mission, int target)
        {
            if (state is not { GameId: "gta3-de", Availability: StatisticsAvailability.Ready }) return null;
            if (state.Statistics.GetValueOrDefault("mission:" + mission) is decimal value && value >= 0)
                return (int)System.Math.Min(value, target);
            return state.Objects.GetValueOrDefault(new("mission", mission)) == GameObjectStatus.Completed ? target : null;
        }

        var medic = new RouteObjective("Медик (любой остров)", "Paramedic (any island)", Progress("paramedic", 12), 12);
        foreach (var (stage, jumps, packages, rc) in Islands)
        {
            yield return new("islands", stage, "ach11", Count(jumps, "mission", "jump-"), jumps.Length);
            yield return new("islands", stage, "ach27", Count(packages, "hidden-package", ""), packages.Length);
            yield return new("islands", stage, "ach20", Count(rc, "mission", "rc-"), rc.Length);

            // Excess fires cannot compensate for missing criminals, or vice versa.
            var fires = new RouteObjective("Пожары", "Fires", Progress("firefighter-" + stage, 20), 20);
            var criminals = new RouteObjective("Преступники", "Criminals", Progress("vigilante-" + stage, 20), 20);
            yield return new("islands", stage, "ach26", fires.Done + criminals.Done, fires.Total + criminals.Total)
            {
                Objectives = [fires, criminals], SharedGoal = medic
            };
        }
    }
}
