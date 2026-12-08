using System.Buffers.Binary;

namespace GameStatsTracker.Games.Gta3De.Runtime;

/// <summary>Only this researched executable is enabled. Never guess another build's layout.</summary>
public sealed record Gta3DeRuntimeProfile(int PickupsRva, int ScriptSpaceRva, int LoadingRva, int StartRva)
{
    public const string SupportedSha256 = "F004DC63A6FF6A1F8D8A5BBA022865C6433BBC6345D68D06088E59AB37EE6041";
    public const int PackageCounterOffset = 0x1094; // ScriptSpace, 1.113 SCM layout

    public static Gta3DeRuntimeProfile Resolve(string sha256, Func<int, int, byte[]> read)
    {
        if (!string.Equals(sha256, SupportedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Эта сборка LibertyCity.exe не проверена: live-чтение отключено.");

        // Each target is resolved from an actual RIP-relative instruction, not from coordinates/values.
        byte[] script = read(0x1039EBA, 13);
        Match(script, "8B 51 18 48 8D 3D ?? ?? ?? ?? 48 03 D7");
        int scriptRva = checked(0x1039EBA + 10 + I32(script, 6));
        byte[] pickups = read(0x1026BEC, 24);
        Match(pickups, "4C 8D 05 ?? ?? ?? ?? C7 02 14 25 00 00 41 B9 50 01 00 00 45 33 DB 48 BB");
        int pickupsRva = checked(0x1026BEC + 7 + I32(pickups, 3));
        byte[] loading = read(0xFEF43F, 37);
        Match(loading, "8B 15 ?? ?? ?? ?? E8 ?? ?? ?? ?? 8B 05 ?? ?? ?? ?? 89 05 ?? ?? ?? ?? C6 05 ?? ?? ?? ?? 01 40 88 3D ?? ?? ?? ??");
        int loadingRva = checked(0xFEF43F + 37 + I32(loading, 33));
        byte[] start = read(0x1057A3E, 13);
        Match(start, "88 05 ?? ?? ?? ?? C7 47 40 03 00 00 00");
        int startRva = checked(0x1057A3E + 6 + I32(start, 2) + 1);
        if (scriptRva != 0x4FD0470 || pickupsRva != 0x5154640 || loadingRva != 0x514B35C || startRva != 0x4D9F8E7)
            throw new InvalidDataException("RIP-адреса не соответствуют проверенному runtime-профилю.");
        return new(pickupsRva, scriptRva, loadingRva, startRva);
    }

    private static int I32(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));

    private static void Match(byte[] data, string pattern)
    {
        var tokens = pattern.Split(' ');
        if (data.Length != tokens.Length || tokens.Where((t, i) => t != "??" && data[i] != Convert.ToByte(t, 16)).Any())
            throw new InvalidDataException("Сигнатура кода игры изменилась: live-чтение отключено.");
    }
}
