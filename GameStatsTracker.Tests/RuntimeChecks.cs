using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Core.Services;

internal static class RuntimeChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        void Reject(Action action, string reason)
        {
            bool rejected = false;
            try { action(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, $"Runtime accepted {reason}");
        }

        var catalogue = new Gta3DeHiddenPackageService(new SaveFileReader())
            .ReadSnapshot(Path.Combine(root, "samples", "E_other_money.sav")).Packages;
        var records = new byte[336 * 32];
        // Deliberately use slots unrelated to script order and non-null object pointers.
        foreach (var p in catalogue)
        {
            var record = records.AsSpan((p.Number + 49) * 32, 32);
            record[0] = 5;
            BinaryPrimitives.WriteInt64LittleEndian(record[4..], 0x1234567890);
            BinaryPrimitives.WriteUInt16LittleEndian(record[16..], 1321);
            BinaryPrimitives.WriteSingleLittleEndian(record[20..], p.X);
            BinaryPrimitives.WriteSingleLittleEndian(record[24..], p.Y);
            BinaryPrimitives.WriteSingleLittleEndian(record[28..], p.Z);
        }
        check(Gta3DeRuntimePackages.Parse(records, 0).All(p => !p.IsCollected), "Runtime 0/100");
        for (int number = 1; number <= 100; number++)
        {
            var single = (byte[])records.Clone();
            single[(number + 49) * 32] = 0;
            var result = Gta3DeRuntimePackages.Parse(single, 1);
            check(result.Single(p => p.IsCollected).Number == number, $"Runtime identity #{number}");
        }
        check(Gta3DeRuntimePackages.Parse(new byte[336 * 32], 100).All(p => p.IsCollected), "Runtime 100/100");
        var moved = (byte[])records.Clone();
        records.AsSpan(50 * 32, 32).CopyTo(moved.AsSpan(300 * 32));
        moved[50 * 32] = 0;
        check(Gta3DeRuntimePackages.Parse(moved, 0).All(p => !p.IsCollected), "Runtime slot reuse");
        Reject(() => Gta3DeRuntimePackages.Parse(records[..^1], 0), "short record array");
        Reject(() => Gta3DeRuntimePackages.Parse(records, 1), "counter mismatch");
        Reject(() => Gta3DeRuntimePackages.Parse(records, -1), "negative counter");
        Reject(() => Gta3DeRuntimePackages.Parse(records, 101), "counter >100");
        var bad = (byte[])records.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(bad.AsSpan(50 * 32 + 16), 999);
        Reject(() => Gta3DeRuntimePackages.Parse(bad, 0), "unknown model");
        bad = (byte[])records.Clone();
        BinaryPrimitives.WriteSingleLittleEndian(bad.AsSpan(50 * 32 + 20), float.NaN);
        Reject(() => Gta3DeRuntimePackages.Parse(bad, 0), "NaN coordinate");
        BinaryPrimitives.WriteSingleLittleEndian(bad.AsSpan(50 * 32 + 20), 99999);
        Reject(() => Gta3DeRuntimePackages.Parse(bad, 0), "unknown coordinate");
        bad = (byte[])records.Clone();
        records.AsSpan(50 * 32, 32).CopyTo(bad.AsSpan(51 * 32));
        Reject(() => Gta3DeRuntimePackages.Parse(bad, 0), "duplicate coordinate");

        // Fake memory transport tests consistency/loading without touching the live game.
        var profile = new Gta3DeRuntimeProfile(100, 20000, 10, 11);
        int countReads = 0, recordReads = 0;
        bool loading = false, changeCount = false, changeStart = false, changeRecords = false, invalidMain = false;
        byte[] Read(int rva, int length)
        {
            if (rva == 20000) return [0x02, 0x00, 0x01];
            if (rva == 20000 + 0x575C) return invalidMain ? new byte[7] : [0xA4, 0x03, 0x4D, 0x41, 0x49, 0x4E, 0];
            if (rva == 10) return [(byte)(loading ? 1 : 0)];
            if (rva == 11) return [(byte)(changeStart && recordReads > 0 ? 1 : 0)];
            if (rva == 20000 + Gta3DeRuntimeProfile.PackageCounterOffset)
            {
                countReads++;
                return BitConverter.GetBytes(changeCount && countReads > 1 ? 1 : 0);
            }
            if (rva == 100)
            {
                recordReads++;
                byte[] result = (byte[])records.Clone();
                if (recordReads == 2)
                {
                    if (changeRecords) result[50 * 32] = 0;
                    else result[50 * 32 + 4] ^= 0xFF; // object pointer volatility is harmless
                }
                return result;
            }
            throw new Exception($"Unexpected read {rva}, {length}");
        }
        check(Gta3DeRuntimeReader.ReadConsistent(profile, Read).Count == 100, "Consistent runtime snapshot");
        loading = true;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, Read), "loading flag");
        loading = false; countReads = recordReads = 0; changeCount = true;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, Read), "counter changed during read");
        countReads = recordReads = 0; changeCount = false; changeStart = true;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, Read), "start flag changed during read");
        countReads = recordReads = 0; changeStart = false; changeRecords = true;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, Read), "record changed during read");
        countReads = recordReads = 0; changeRecords = false; invalidMain = true;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, Read), "missing MAIN script");

        // Same count but different collected identities must also be rejected.
        int reads = 0;
        byte[] ReadSwapping(int rva, int length)
        {
            if (rva == profile.ScriptSpaceRva + Gta3DeRuntimeProfile.PackageCounterOffset)
                return BitConverter.GetBytes(1);
            if (rva == profile.PickupsRva)
            {
                var result = (byte[])records.Clone();
                result[(50 + reads++) * 32] = 0;
                return result;
            }
            return Read(rva, length);
        }
        invalidMain = false;
        Reject(() => Gta3DeRuntimeReader.ReadConsistent(profile, ReadSwapping), "same counter, different identities");

        // Profile resolves real RIP displacement values, rejects unknown builds and patched code.
        var instructions = new Dictionary<int, byte[]>
        {
            [0x1039EBA] = Convert.FromHexString("8B5118488D3DAC65F9034803D7"),
            [0x1026BEC] = Convert.FromHexString("4C8D054DDA1204C7021425000041B9500100004533DB48BB"),
            [0xFEF43F] = Convert.FromHexString("8B151BBF1504E8F63BFEFF8B0510BF15048905EAAEDA03C605DFAEDA030140883DF8BE1504"),
            [0x1057A3E] = Convert.FromHexString("8805A27ED403C7474003000000")
        };
        byte[] Code(int rva, int length)
        {
            check(instructions[rva].Length == length, "Profile signature length");
            return instructions[rva];
        }
        var resolved = Gta3DeRuntimeProfile.Resolve(Gta3DeRuntimeProfile.SupportedSha256, Code);
        check(resolved.PickupsRva == 0x5154640 && resolved.ScriptSpaceRva == 0x4FD0470 &&
            resolved.LoadingRva == 0x514B35C && resolved.StartRva == 0x4D9F8E7, "RIP targets");
        Reject(() => Gta3DeRuntimeProfile.Resolve("unverified", Code), "unknown executable hash");
        instructions[0x1039EBA][0] = 0x90;
        Reject(() => Gta3DeRuntimeProfile.Resolve(Gta3DeRuntimeProfile.SupportedSha256, Code), "patched code");
        instructions[0x1039EBA][0] = 0x8B;
        instructions[0x1039EBA][6]++;
        Reject(() => Gta3DeRuntimeProfile.Resolve(Gta3DeRuntimeProfile.SupportedSha256, Code), "wrong RIP target");
        Console.WriteLine("PASS runtime: identities, slot reuse, loading, torn reads, version/signature guard");
    }

    public static async Task RunLiveAsync(Action<bool, string> check)
    {
        var locator = new Gta3DeSaveLocator();
        var paths = locator.FindAllSavesByNewest();
        var versions = paths.ToDictionary(p => p, p => (new FileInfo(p).Length, File.GetLastWriteTimeUtc(p),
            Hash: Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))));
        using var reader = new Gta3DeRuntimeReader();
        var times = new List<double>();
        int ready = 0;
        Gta3DeRuntimeResult? last = null;
        for (int i = 0; i < 44; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = reader.Read();
            watch.Stop();
            if (result.State == RuntimeReadState.Ready)
            {
                ready++;
                times.Add(watch.Elapsed.TotalMilliseconds);
                check(result.Packages!.Packages.Count(p => p.IsCollected) == result.Packages.CollectedCount,
                    "Live counter/catalogue mismatch");
                last = result;
            }
            else check(result.State == RuntimeReadState.Loading, result.Message);
            await Task.Delay(250);
        }
        check(ready >= 35, "Too few consistent live snapshots");
        foreach (var (path, version) in versions)
            check(new FileInfo(path).Length == version.Length && File.GetLastWriteTimeUtc(path) == version.Item2 &&
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))) == version.Hash,
                $"Save changed during read-only live smoke: {path}");
        Console.WriteLine($"PASS live: {ready}/44 ready polls, mean {times.DefaultIfEmpty().Average():F2} ms, " +
            $"max {times.DefaultIfEmpty().Max():F2} ms; {last?.Packages?.CollectedCount}/100; collected " +
            string.Join(", ", last?.Packages?.Packages.Where(p => p.IsCollected).Select(p => $"#{p.Number}") ?? []) +
            $"; {paths.Count} saves unchanged (SHA-256, timestamps, size).");
    }
}
