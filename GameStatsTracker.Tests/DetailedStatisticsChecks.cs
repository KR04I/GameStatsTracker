using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Readers;
using GameStatsTracker.Games.Gta3De.Runtime;

internal static class DetailedStatisticsChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        foreach (var path in Directory.GetFiles(Path.Combine(root, "samples"), "*.sav"))
        {
            var snapshot = Gta3DeDetailedStatisticsReader.ReadSave(File.ReadAllBytes(path), "save");
            var rows = snapshot.Rows.ToDictionary(r => r.Id);
            bool early = Path.GetFileName(path).StartsWith("E") || Path.GetFileName(path).StartsWith("F");
            check(!snapshot.IsLive, "Save must not be live");
            check(rows["taxi"].Value == (early ? 0 : 100), "Taxi passengers, not earnings");
            check(rows["gangs"].Value == (early ? Path.GetFileName(path).StartsWith("F") ? 1 : 0 : 201), "Gang sum");
            check(rows["melee"].Value == (early ? 0 : 25), "Melee gang kills");
            check(rows["bribes"].Value == (early ? 0 : 5), "Escape Artist counts police bribes, not extinguished fires");
            check(rows["criminals-total"].Value == (early ? 0 : 21), "Vigilante lifetime");
            check(rows["fires-total"].Value == (early ? 0 : 36), "Firefighter lifetime");
            check(rows["medic-best"].Value == (early ? 0 : 12), "Medic record");
            check(rows["completion"].Value == 100m * (early ? 1 : 23) / 154, "Completion denominator");
            check(rows["weapon-kills"].Value is null && rows["medic-completed"].Value is null, "Unsupported counters unavailable");
            int expectedRank = Path.GetFileName(path) switch
            {
                "A_baseline.sav" or "B_control.sav" => 2030,
                "C_money.sav" => 2032, "D_money.sav" => 2033, "D_money_spent.sav" => 2031,
                "E_other_money.sav" => 7, "E2_other_money_after.sav" => 9,
                "F_variable_tail_2540.sav" => 12, _ => throw new Exception("Unknown sample")
            };
            check(rows["rank"].Value == expectedRank, "Criminal rating sample regression: " + path);
        }
        check(Gta3DeDetailedStatisticsReader.Empty("loading").Rows.All(r => r.Value is null), "Unavailable must clear all values");

        var profile = new Gta3DeRuntimeProfile(100, 20000, 10, 11);
        var memory = new Dictionary<int, byte[]>();
        void Set(int rva, int value) => memory[rva] = BitConverter.GetBytes(value);
        memory[10] = [0]; memory[11] = [0]; memory[0x4FC306F] = [0];
        memory[20000] = [2, 0, 1]; memory[20000 + 0x575C] = [0xA4, 3, 0x4D, 0x41, 0x49, 0x4E, 0];
        Set(0x5039448, 23); Set(0x5039440, 154); Set(0x516E158, 1000);
        Set(0x503A564, 108); Set(0x503A560, 21); Set(0x503A588, 36); Set(0x503A5C4, 9);
        Set(20000 + 1524 + 8, 1); Set(20000 + 5764 + 8, 7);
        Set(20000 + 1516 + 8, 0); Set(20000 + 5584 + 8, 99);
        Set(20000 + 4364 + 8, 21); Set(20000 + 4368 + 8, 20); Set(20000 + 4372 + 8, 4);
        byte[] Read(int rva, int length) => memory.TryGetValue(rva, out var bytes) ? bytes : new byte[length];
        var live = Gta3DeDetailedStatisticsReader.ReadRuntime(profile, Read);
        var values = live.Rows.ToDictionary(r => r.Id);
        check(live.IsLive && values["money"].Value == 1000, "Live wallet");
        check(values["bribes"].Value == 9 && values["criminals-total"].Value == 21 && values["fires-total"].Value == 36,
            "Live bribes, Vigilante and Firefighter are independent of lives saved");
        Set(0x503A588, 37);
        check(Gta3DeDetailedStatisticsReader.ReadRuntime(profile, Read).Rows.Single(r => r.Id == "bribes").Value == 9,
            "Putting out another fire cannot advance Escape Artist");
        check(values["police-session"].Value == 7 && values["fire-session"].Value is null, "Inactive stale session hidden");
        check(values["police-portland"].Value == 21 && values["police-staunton"].Value == 20 && values["police-shoreside"].Value == 4, "Separate island counters");
        Set(0x5039440, 0);
        check(Gta3DeDetailedStatisticsReader.ReadRuntime(profile, Read).Rows.Single(r => r.Id == "completion").Value is null, "Zero denominator");
        void Reject(Func<int, int, byte[]> read, string reason)
        {
            bool rejected = false;
            try { Gta3DeDetailedStatisticsReader.ReadRuntime(profile, read); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, reason);
        }
        memory[10] = [1]; Reject(Read, "Reject loading"); memory[10] = [0];
        memory[20000] = [0, 0, 0]; Reject(Read, "Reject uninitialised MAIN"); memory[20000] = [2, 0, 1];
        memory[0x4FC306F] = [2]; Reject(Read, "Reject unknown player"); memory[0x4FC306F] = [0];
        Set(20000 + 1524 + 8, 2); Reject(Read, "Reject unknown active flag"); Set(20000 + 1524 + 8, 1);
        int reads = 0;
        Reject((rva, length) => rva == 0x516E158 ? BitConverter.GetBytes(++reads) : Read(rva, length), "Reject torn snapshot");
        Set(0x5039454, -1); Reject(Read, "Reject negative statistic");
        CriminalRatingChecks.Run(check);
    }
}
