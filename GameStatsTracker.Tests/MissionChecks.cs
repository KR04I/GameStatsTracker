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
        var rampages = catalog.Where(m => m.Id.StartsWith("rampage-", StringComparison.Ordinal)).ToArray();
        check(rampages.Select(m => m.Id).SequenceEqual(Enumerable.Range(1, 20).Select(i => $"rampage-{i}")) && catalog.All(m => m.Id != "rampages"),
            "Each rampage is counted once in script order");
        var project = GameStatsTracker.SDK.GameProject.Read(Path.Combine(root, "Modules", "Gta3De", "Project", "game.gstproj"));
        var missionIds = project.Catalog.Objects.Where(o => o.Kind == "mission").Select(o => o.ObjectId).ToHashSet();
        check(missionIds.SetEquals(catalog.Select(m => m.Id)), "Packaged mission IDs match the game reader");
        check(catalog.Count == 124 && !missionIds.Overlaps(["firefighter", "vigilante"]),
            "Island missions must replace both aggregate rows");
        check(catalog.Single(m => m.Id == "rc-3") is { EnglishTitle: "Casino Calamity", Symbol: "MAIN.FLAG_RC4_PASSED", RuntimeOffset: 0x690 } &&
            catalog.Single(m => m.Id == "rc-4") is { EnglishTitle: "Rumpo Rampage", Symbol: "MAIN.FLAG_RC3_PASSED", RuntimeOffset: 0x68C },
            "RC Toyz stable IDs must retain the DE Casino/Rumpo flag mapping");
        foreach (string path in Directory.GetFiles(Path.Combine(root, "samples"), "*.sav"))
        {
            byte[] data = File.ReadAllBytes(path);
            var original = (byte[])data.Clone();
            var snapshot = Gta3DeMissionReader.ReadSave(data, path, "test");
            check(snapshot.Missions.Count == catalog.Count, "Mission save catalogue incomplete: " + path);
            check(snapshot.Missions.Single(m => m.Definition.Id == "intro").IsCompleted == true, "Intro flag not read by name: " + path);
            check(snapshot.Missions.Where(m => m.Definition.Symbol is not null).All(m => m.Value.HasValue), "Missing named save mission: " + path);
            check(snapshot.Missions.All(m => m.IsCompleted.HasValue), "Unknown mission status in reference save: " + path);
            var services = snapshot.Missions.Where(m => m.Definition.Category == "Служебные задания").ToDictionary(m => m.Definition.Id);
            bool early = Path.GetFileName(path)[0] is 'E' or 'F';
            var game = GameStatsTracker.Core.Statistics.GameStateSnapshot.Create("gta3-de", "test", "save",
                GameStatsTracker.Core.Statistics.StatisticsAvailability.Ready, "", []) with
            {
                Statistics = snapshot.Counters.ToDictionary(p => p.Key, p => p.Value)
            };
            var responders = GtaIslandProgress.Read(game).Where(p => p.Achievement == "ach26").ToArray();
            check(responders.Select(p => p.Done).SequenceEqual([early ? 0 : 40, 0, 0]) &&
                responders.All(p => p.SharedGoal?.Done == (early ? 0 : 12)), "Island and paramedic progress from save: " + path);
            check(services.Count == 8 && services["taxi"].Value == (early ? 0 : 100) && services["paramedic"].Value == (early ? 0 : 12),
                "Taxi total and best completed paramedic level: " + path);
            check(services["firefighter-portland"].Value == (early ? 0 : 36) && services["vigilante-portland"].Value == (early ? 0 : 21) &&
                services.Values.Count(m => m.IsCompleted == true) == (early ? 0 : 4), "Portland services: " + path);
            check(services["firefighter-staunton"].Value == 0 && services["firefighter-shoreside"].Value == 0 &&
                services["vigilante-staunton"].Value == 0 && services["vigilante-shoreside"].Value == 0,
                "Island totals leaked to another island: " + path);
            check(snapshot.Missions.Single(m => m.Definition.Id == "import-export").Value == 0, "Initial vehicle lists: " + path);
            check(data.SequenceEqual(original), "Mission reader changed save bytes");
            var jumpSymbols = Gta3DeMissionReader.ReadJumpSymbolOffsets(data);
            check(catalog.Where(m => m.Id.StartsWith("jump-")).All(m =>
                jumpSymbols.TryGetValue(m.Symbol!, out int offset) && m.RuntimeOffset == offset + 8),
                "Runtime jump offsets match named DE metadata: " + path);
            var flags = snapshot.Missions.Where(m => m.Definition.Category == "Ярость").ToArray();
            check(flags.Length == 20 && flags.All(m => m.Value is 0 or 1), "All twenty named rampage flags available: " + path);
            if (Path.GetFileName(path) is "A_baseline.sav" or "E_other_money.sav")
            {
                int completed = Path.GetFileName(path) == "A_baseline.sav" ? 6 : 0;
                check(flags.Where(m => m.IsCompleted == true).Select(m => m.Definition.Id).SequenceEqual(rampages.Take(completed).Select(m => m.Id)),
                    "Individual rampage flags in the reference save: " + path);
            }
            int metadata = 40 + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(36)) + 118 + 4;
            if (Path.GetFileName(path) == "E_other_money.sav")
            {
                // Exercise each named save flag independently of the aggregate counter and pickup handles.
                var copy = (byte[])data.Clone();
                int globals = metadata + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(metadata - 4)) + 8 + 12;
                CheckServiceFields(data, globals, check);
                // Exercise the two DE flags independently, using their actual offsets in this fixture.
                foreach (var (index, expected) in new[] { (1672, "rc-3"), (1668, "rc-4") })
                {
                    BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(globals + index), 1);
                    var rc = Gta3DeMissionReader.ReadSave(copy, path, "rc");
                    check(rc.Missions.Where(m => m.Definition.Contact == "RC Toyz" && m.IsCompleted == true)
                        .Select(m => m.Definition.Id).SequenceEqual([expected]), "Incorrect RC save flag: " + expected);
                    BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(globals + index), 0);
                }
                foreach (var mission in rampages)
                {
                    int offset = globals + mission.RuntimeOffset!.Value - 8;
                    copy[offset] = 1;
                    var read = Gta3DeMissionReader.ReadSave(copy, path, "rampage");
                    check(read.Missions.Where(m => m.Definition.Category == "Ярость" && m.IsCompleted == true)
                        .Select(m => m.Definition.Id).SequenceEqual([mission.Id]), "Save and runtime agree for " + mission.Id);
                    copy[offset] = 0;
                }
            }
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
        bool RaceCompleted() => Gta3DeMissionReader.ParseRuntime(script).Single(m => m.Definition.Id == "courtney-1").IsCompleted == true;
        foreach (int offset in new[] { 0x56C, 0x570, 0x574, 0x578 })
        {
            script[offset] = 1;
            check(RaceCompleted(), $"Courtney race completion from {offset:X}");
            script[offset] = 0;
        }
        check(!RaceCompleted(), "Courtney race completion leaked into earlier save");
        script[0xCA4] = 1; // Observed first completion: USJ.FLAG_USJ10_PASSED.
        var firstJump = Gta3DeMissionReader.ParseRuntime(script).Where(m => m.Definition.Id.StartsWith("jump-")).ToArray();
        check(firstJump.Length == 20 && firstJump.All(m => m.Value.HasValue), "All live jumps have known state");
        check(firstJump.Count(m => m.IsCompleted == true) == 1 && firstJump.Single(m => m.IsCompleted == true).Definition.Id == "jump-10",
            "First live jump is exactly jump-10, not aggregate counter");
        script[0xCA4] = 0;
        script[0xD6C] = 6; // The total alone cannot identify the completed rampages.
        script[0xD70] = 1; // Pickup handle, not a completion flag.
        script[0xE0C] = 1;
        check(Gta3DeMissionReader.ParseRuntime(script).Where(m => m.IsCompleted == true).Select(m => m.Definition.Id)
            .SequenceEqual(["rampage-20"]), "Only the last rampage is complete");
        script[0xD6C] = script[0xD70] = script[0xE0C] = 0;
        foreach (var mission in catalog.Where(m => m.RuntimeOffset.HasValue))
        {
            int offset = mission.RuntimeOffset!.Value;
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(offset), mission.Required);
            var snapshot = Gta3DeMissionReader.ParseRuntime(script);
            check(snapshot.Single(m => m.Definition.Id == mission.Id).IsCompleted == true, "Runtime mission identity: " + mission.Id);
            check(snapshot.Any(row => (row.Definition.Id is "courtney-2" or "courtney-3" or "courtney-4") && row.IsCompleted == true) ? snapshot.Count(row => row.IsCompleted == true) == 2 && snapshot.Single(row => row.Definition.Id == "courtney-1").IsCompleted == true : (snapshot.Count(m => m.IsCompleted == true) == 1), "Runtime flag affected another mission");
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(offset), 0);
        }
        var model = new MissionsViewModel();
        CheckServiceRows(model, check);
        model.Apply(new("test", "session", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Status == "Не пройдено", "Incomplete mission status");
        script[0x400] = 1;
        model.Apply(new("live", "new-session", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Indicator == "✓", "Completed mission checkmark");
        script[0x400] = 0;
        model.Apply(new("live", "old-slot", Gta3DeMissionReader.ParseRuntime(script)));
        check(model.Rows.First(r => r.Definition.Id == "luigi-1").Status == "Не пройдено", "Mission rollback was merged");
        check(catalog.Single(m => m.Id == "rc-1").RuntimeOffset == 0x684 &&
            catalog.Single(m => m.Id == "rc-2").RuntimeOffset == 0x688, "RC1/RC2 offsets differ from DE symbols and autosplitter");
        script[0x684] = 1; script[0x688] = 2; // Replay counter still means completed.
        script[0x690] = 1; // Casino completed, Rumpo still pending.
        model.Apply(new("live", "rc-completed", Gta3DeMissionReader.ParseRuntime(script)));
        var rcRows = model.Rows.Where(r => r.Definition.Contact == "RC Toyz").ToArray();
        check(rcRows.Select(r => r.Indicator).SequenceEqual(["✓", "✓", "✓", "✗"]) &&
            rcRows.Single(r => r.Definition.Id == "rc-3").Status == "Пройдено", "Casino completion assigned to the wrong RC mission");
        script[0x690] = 0; script[0x68C] = 1;
        model.Apply(new("live", "rc-rumpo", Gta3DeMissionReader.ParseRuntime(script)));
        check(rcRows.Select(r => r.Indicator).SequenceEqual(["✓", "✓", "✗", "✓"]), "Rumpo completion assigned to Casino");
        script[0x684] = script[0x688] = script[0x68C] = 0;
        model.Apply(new("live", "old-slot", Gta3DeMissionReader.ParseRuntime(script)));
        check(rcRows.All(r => r.Status == "Не пройдено"), "RC rollback retained completion");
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
        script[0x684] = script[0x688] = script[0x690] = 1;
        check(Gta3DeRuntimeReader.ReadMissionsConsistent(profile, StableRead)
            .Where(m => m.Definition.Contact == "RC Toyz").Select(m => m.IsCompleted)
            .SequenceEqual([true, true, true, false]), "Consistent runtime read did not include all RC flags");
        reads = 0;
        byte[] TornRcRead(int rva, int length)
        {
            if (rva != profile.ScriptSpaceRva) return Read(rva, length);
            byte[] copy = script[..length];
            if (++reads == 2) copy[0x690] = 0;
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
        reads = 0;
        byte[] TornRampageRead(int rva, int length)
        {
            if (rva != profile.ScriptSpaceRva) return Read(rva, length);
            byte[] copy = script[..length];
            if (++reads == 2) copy[0xE0C] = 1;
            return copy;
        }
        rejected = false;
        try { Gta3DeRuntimeReader.ReadMissionsConsistent(profile, TornRampageRead); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Torn final rampage snapshot accepted");
        int records = 0;
        byte[] MedicRead(int rva, int length) => rva == 0x503A51C ? BitConverter.GetBytes(++records == 1 ? 11 : 12) : StableRead(rva, length);
        rejected = false;
        try { Gta3DeRuntimeReader.ReadMissionsConsistent(profile, MedicRead); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Torn paramedic record accepted");
        check(Gta3DeRuntimeReader.ReadMissionsConsistent(profile, MedicRead).Single(m => m.Definition.Id == "paramedic").IsCompleted == true,
            "Stable paramedic record missing from live snapshot");
    }

    private static void CheckServiceFields(byte[] original, int globals, Action<bool, string> check)
    {
        // Offsets here belong to the E_other_money fixture. Production saves use named DE globals.
        var data = (byte[])original.Clone();
        var script = new byte[Gta3DeMissionReader.RuntimeReadLength];
        script[0] = 2; script[2] = 1;
        void Set(int offset, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(globals + offset), value);
            BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(offset + 8), value);
        }
        void Verify(string id, int? expected, bool? completed)
        {
            var save = Gta3DeMissionReader.ReadSave(data, "services", "sample").Missions.Single(m => m.Definition.Id == id);
            var live = Gta3DeMissionReader.ParseRuntime(script).Single(m => m.Definition.Id == id);
            check(save.Value == expected && save.IsCompleted == completed && live == save,
                $"Save/live service status: {id}, expected {expected}");
        }
        (string Id, int Offset, int Goal)[] fields =
        [
            ("taxi", 1604, 100),
            ("firefighter-portland", 4396, 20), ("firefighter-staunton", 4400, 20), ("firefighter-shoreside", 4404, 20),
            ("vigilante-portland", 4364, 20), ("vigilante-staunton", 4368, 20), ("vigilante-shoreside", 4372, 20)
        ];
        foreach (var (id, offset, goal) in fields)
        {
            Set(offset, goal - 1);
            Verify(id, goal - 1, false);
            Set(offset, goal);
            Verify(id, goal, true);
            Set(offset, 0);
        }
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(globals + 5256), 13);
        check(Gta3DeMissionReader.ReadSave(data, "medic", "sample").Missions.Single(m => m.Definition.Id == "paramedic").IsCompleted == false,
            "Current ambulance attempt overrode the saved record");
        Set(3776, 15); Set(3980, 15); Set(4196, 7); Set(4200, 1);
        Verify("import-export", 0, false);
        Set(3776, 16);
        Verify("import-export", 1, false);
        Set(4204, 1); Set(4200, 0);
        Verify("import-export", 2, false);
        Set(3980, 16);
        Verify("import-export", 3, true);
        Set(4204, 2);
        Verify("import-export", null, null);
        Set(4204, 1); Set(3980, 17);
        Verify("import-export", null, null);
    }

    private static void CheckServiceRows(MissionsViewModel model, Action<bool, string> check)
    {
        var script = new byte[Gta3DeMissionReader.RuntimeReadLength];
        script[0] = 2; script[2] = 1;
        var rows = model.Rows.ToDictionary(r => r.Definition.Id);
        void Apply(int? best) => model.Apply(new("live", "service", Gta3DeMissionReader.ParseRuntime(script, best)));
        Apply(11);
        check(rows["paramedic"] is { Status: "Не пройдено", Counter: "11/12" }, "Paramedic level 11 is incomplete");
        script[0x64C] = 100; script[0x1134] = 36; script[0x1114] = 21;
        Apply(12);
        check(rows["paramedic"] is { Status: "Пройдено", Counter: "12/12" } && rows["taxi"] is { Status: "Пройдено", Counter: "100/100" },
            "Service progress displayed incorrectly");
        check(rows["firefighter-portland"] is { Status: "Пройдено", Counter: "20/20 · всего 36" } &&
            rows["vigilante-portland"] is { Status: "Пройдено", Counter: "20/20 · всего 21" }, "Over-target totals must remain visible");
        check(rows.Values.Count(r => r is { Status: "Не пройдено", Counter: "0/20", HasCounter: true }) == 4 &&
            rows["import-export"].Counter == "0/3" && rows.Values.All(r => r.Status != "Нет данных"), "Known zeroes and list progress");
        Apply(null);
        check(rows["paramedic"] is { Status: "Нет данных", HasCounter: false }, "Missing record shown as zero");
        model.SetUnavailable("Loading");
        check(model.Rows.All(r => !r.HasCounter), "Loading retained a previous service counter");
    }
}
