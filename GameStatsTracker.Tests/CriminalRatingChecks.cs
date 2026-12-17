using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

internal static class CriminalRatingChecks
{
    public static void Run(Action<bool, string> check)
    {
        var stats = Gta3DeCriminalRating.Inputs.ToDictionary(p => p.SaveOffset, _ => 0);
        int? Read(int offset) => stats.TryGetValue(offset, out var value) ? value : null;
        int? Rank(int money = 0) => Gta3DeCriminalRating.Calculate(Read, money);
        check(Rank() == 0, "Empty rank");
        check(Rank(1999) == 1, "Rank money uses integer thousands");
        stats[0x8C] = 1; stats[0x90] = 2;
        check(Rank(10000) == 1 && Rank() == 0, "Rank penalties and base floor");
        stats[0x8C] = stats[0x90] = 0;
        stats[0x7C] = 100; stats[0x80] = 100;
        check(Rank() == 1, "Accuracy bonus excluded at exactly 100 shots; hits division remains");
        stats[0x7C] = 101;
        check(Rank() == 496, "Accuracy bonus above 100 shots");
        stats[0x7C] = stats[0x80] = 0;
        stats[0x74] = 154; stats[0x70] = 1;
        check(Rank() == 6, "Progress float truncation");
        stats[0x74] = 0;
        check(Rank() == 0, "Zero progress denominator skipped");
        check(Rank(6000000) == 3521, "First rank cap");
        stats[0xC8] = 1;
        check(Rank(6000000) == 4552, "Second rank cap");
        stats[0xCC] = 1;
        check(Rank(6000000) == 6000, "Both caps released");
        stats[0x6C] = 1; stats[0xF8] = 2; stats[0xFC] = 3;
        stats[0xF4] = 4; stats[0xF0] = 5; stats[0x198] = 6; stats[0x88] = 7;
        check(Rank() == 103, "Rank component weights");
        foreach (int key in stats.Keys.ToArray()) stats[key] = 0;
        stats[0xF8] = 12; stats[0xFC] = 36; stats[0x80] = 608;
        stats[0xF4] = 21; stats[0xF0] = 108; stats[0x198] = 515;
        stats[0x7C] = 755; stats[0x74] = 154; stats[0x70] = 40; stats[0x88] = 17;
        check(Rank(976455) == 2528, "Read-only research live capture regression (not menu validation)");
        stats.Remove(0x198);
        check(Rank() is null && Gta3DeCriminalRating.Calculate(Read, null) is null, "Missing rank inputs unavailable");
        check(Gta3DeStatisticCatalog.All.Any(s => s.Id == "rank"), "Rank available for achievement binding");
    }
}
