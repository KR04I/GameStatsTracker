using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Readers;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.Desktop.ViewModels;

internal static class MissionChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var catalog = Gta3DeMissionCatalog.All;
        check(catalog.Select(m => m.Id).Distinct().Count() == catalog.Count, "Duplicate mission identities");
        foreach (string path in Directory.GetFiles(Path.Combine(root, "samples"), "*.sav"))
        {
            byte[] data = File.ReadAllBytes(path);
            var original = (byte[])data.Clone();
            var snapshot = Gta3DeMissionReader.ReadSave(data, path, "test");
            check(snapshot.Missions.Count == catalog.Count, "Mission save catalogue incomplete: " + path);
            check(snapshot.Missions.Single(m => m.Definition.Id == "intro").IsCompleted == true, "Intro flag not read by name: " + path);
            check(snapshot.Missions.Where(m => m.Definition.Symbol is not null).All(m => m.Value.HasValue), "Missing named save mission: " + path);
            check(data.SequenceEqual(original), "Mission reader changed save bytes");
            var jumpSymbols = Gta3DeMissionReader.ReadJumpSymbolOffsets(data);
            check(catalog.Where(m => m.Id.StartsWith("jump-")).All(m =>
                jumpSymbols.TryGetValue(m.Symbol!, out int offset) && m.RuntimeOffset == offset + 8),
                "Runtime jump offsets match named DE metadata: " + path);
            int metadata = 40 + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(36)) + 118 + 4;
            byte[] damaged = (byte[])data.Clone(); damaged[metadata] ^= 0xFF;
            bool invalid = false;
            try { Gta3DeMissionReader.ReadSave(damaged, path, "bad"); }
            catch (InvalidDataException) { invalid = true; }
            check(invalid, "Corrupted mission metadata accepted");
            Console.WriteLine($"PASS missions {Path.GetFileName(path)}: {snapshot.Missions.Count(m => m.IsCompleted == true)} completed, {snapshot.Missions.Count(m => m.Value.HasValue)} known");
        }
        byte[] script = new byte[Gta3DeMissionReader.RuntimeReadLength]; script[0] = 2; script[2] = 1;
        script[0x4D0] = 1; // Historical completion remains set while the repeatable chain flag is zero.
        check(Gta3DeMissionReader.ParseRuntime(script).Single(m => m.Definition.Id == "elburro-1").IsCompleted == true,
            "Turismo replay reset historical completion");
        script[0x4D0] = 0; script[0x478] = 1;
        check(Gta3DeMissionReader.ParseRuntime(script).Single(m => m.Definition.Id == "elburro-1").IsCompleted == false,
            "Turismo uses temporary chain flag instead of historical completion");
        script[0x478] = 0;
        script[0xCA4] = 1; // Observed first completion: USJ.FLAG_USJ10_PASSED.
        var firstJump = Gta3DeMissionReader.ParseRuntime(script).Where(m => m.Definition.Id.StartsWith("jump-")).ToArray();
        check(firstJump.Length == 20 && firstJump.All(m => m.Value.HasValue), "All live jumps have known state");
        check(firstJump.Count(m => m.IsCompleted == true) == 1 && firstJump.Single(m => m.IsCompleted == true).Definition.Id == "jump-10",
            "First live jump is exactly jump-10, not aggregate counter");
        script[0xCA4] = 0;
        foreach (var mission in catalog.Where(m => m.RuntimeOffset.HasValue))
        {
            int offset = mission.RuntimeOffset!.Value;
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(offset), 1);
            var snapshot = Gta3DeMissionReader.ParseRuntime(script);
            check(snapshot.Single(m => m.Definition.Id == mission.Id).IsCompleted == true, "Runtime mission identity: " + mission.Id);
            check(snapshot.Count(m => m.IsCompleted == true) == 1, "Runtime flag affected another mission");
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(offset), 0);
        }
        var model = new MissionsViewModel();
        model.Apply(new("test", "session", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Status == "Не пройдено", "Incomplete mission status");
        script[0x400] = 1;
        model.Apply(new("live", "new-session", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Indicator == "✓", "Completed mission checkmark");
        script[0x400] = 0;
        model.Apply(new("live", "old-slot", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Status == "Не пройдено", "Mission rollback was merged");
        check(model.Rows.First(r => r.Definition.Id == "rc-3").Status == "Нет данных", "Unconfirmed runtime RC reported incomplete");
        check(model.Rows.First(r => r.Definition.Id == "rc-4").Status == "Нет данных", "Unconfirmed runtime RC4 reported incomplete");
        check(catalog.Single(m => m.Id == "rc-1").RuntimeOffset == 0x684 &&
            catalog.Single(m => m.Id == "rc-2").RuntimeOffset == 0x688, "RC1/RC2 offsets differ from DE symbols and autosplitter");
        script[0x684] = 1; script[0x688] = 2; // Replay counter still means completed.
        model.Apply(new("live", "rc-completed", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.Where(r => r.Definition.Id is "rc-1" or "rc-2").All(r => r.Status == "Пройдено" && r.Indicator == "✓"),
            "Completed RC1/RC2 show unknown or incomplete");
        script[0x684] = 0; script[0x688] = 0;
        model.Apply(new("live", "old-slot", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.Where(r => r.Definition.Id is "rc-1" or "rc-2").All(r => r.Status == "Не пройдено"), "RC rollback retained completion");
        model.SetUnavailable("Loading");
        check(model.Rows.All(r => r.Status == "Нет данных"), "Loading leaves red/green mission states");
        var profile = new Gta3DeRuntimeProfile(0x2000, 0x10000, 1, 2);
        int reads = 0;
        byte[] Read(int rva, int length)
        {
            if (rva == profile.ScriptSpaceRva + 0x575C) return [0xA4, 3, 0x4D, 0x41, 0x49, 0x4E, 0];
            if (rva == profile.ScriptSpaceRva)
            {
                byte[] copy = (byte[])script.Clone(); if (++reads == 2) copy[0x400] = 1; return copy;
            }
            return new byte[length];
        }
        bool rejected = false;
        try { Gta3DeRuntimeReader.ReadMissionsConsistent(profile, Read); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Torn mission snapshot accepted");
        byte[] StableRead(int rva, int length) => rva == profile.ScriptSpaceRva ? script[..length] : Read(rva, length);
        script[0x684] = 1; script[0x688] = 1;
        check(Gta3DeRuntimeReader.ReadMissionsConsistent(profile, StableRead)
            .Where(m => m.Definition.Id is "rc-1" or "rc-2").All(m => m.IsCompleted == true),
            "Consistent runtime read did not include RC1/RC2");
        reads = 0;
        byte[] TornRcRead(int rva, int length)
        {
            if (rva != profile.ScriptSpaceRva) return Read(rva, length);
            byte[] copy = script[..length];
            if (++reads == 2) copy[0x688] = 0;
            return copy;
        }
        rejected = false;
        try { Gta3DeRuntimeReader.ReadMissionsConsistent(profile, TornRcRead); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Torn RC snapshot accepted");
        reads = 0;
        byte[] TornJumpRead(int rva, int length)
        {
            if (rva != profile.ScriptSpaceRva) return Read(rva, length);
            byte[] copy = script[..length];
            if (++reads == 2) copy[0xCCC] = 1;
            return copy;
        }
        rejected = false;
        try { Gta3DeRuntimeReader.ReadMissionsConsistent(profile, TornJumpRead); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Torn final jump snapshot accepted");
    }
}
