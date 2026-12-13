using System.Buffers.Binary;
using System.Diagnostics;
using GameStatsTracker.Games.Gta3De.Readers;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.Games.Gta3De.Services;

namespace GameStatsTracker.Cli;

internal static class JumpDiagnostics
{
    public static void Run()
    {
        var symbols = new Dictionary<string, int>();
        foreach (string path in new Gta3DeSaveLocator().FindAllSavesByNewest().Take(2))
        {
            byte[] data = File.ReadAllBytes(path);
            foreach (var pair in Gta3DeMissionReader.ReadJumpSymbolOffsets(data)) symbols[pair.Key] = pair.Value;
            var snapshot = Gta3DeMissionReader.ReadSave(data, path, "diagnostic");
            Console.WriteLine($"SAVE {path} · {File.GetLastWriteTime(path):O}");
            foreach (var m in snapshot.Missions.Where(m => m.Definition.Id.StartsWith("jump-")))
                Console.WriteLine($"{m.Definition.Id}: {m.Value}");
        }
        if (Process.GetProcessesByName("LibertyCity").Length == 1)
        {
            using var process = new ReadOnlyGameProcess(Process.GetProcessesByName("LibertyCity").Single());
            using var exe = File.OpenRead(process.ExecutablePath);
            var profile = Gta3DeRuntimeProfile.Resolve(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(exe)), process.Read);
            Console.WriteLine("LIVE named globals (metadata offset + 8):");
            foreach (var pair in symbols)
            {
                int offset = pair.Value + 8;
                Console.WriteLine($"{pair.Key} save=0x{pair.Value:X} runtime=0x{offset:X} value={BinaryPrimitives.ReadInt32LittleEndian(process.Read(profile.ScriptSpaceRva + offset, 4))}");
            }
            var jumps = Gta3DeRuntimeReader.ReadMissionsConsistent(profile, process.Read)
                .Where(m => m.Definition.Id.StartsWith("jump-", StringComparison.Ordinal)).ToArray();
            Console.WriteLine($"LIVE production reader: {jumps.Count(m => m.IsCompleted == true)}/20 completed, {jumps.Count(m => m.Value.HasValue)}/20 known");
            foreach (var jump in jumps.Where(m => m.IsCompleted == true)) Console.WriteLine($"Completed: {jump.Definition.Id}");
        }
    }
}
