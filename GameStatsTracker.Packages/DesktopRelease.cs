using System.Text.Json.Serialization;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Packages;

public sealed record DesktopRelease(string Channel, string Version, long Size, string Sha256)
{
    public const string ManifestName = "desktop.json";
    // Older manifests and the separate beta channel have no revision field.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Revision { get; init; }
    [JsonIgnore] public string InstallerName => FileName(Version);
    public static string FileName(string version) => $"GameStatsTracker-{version}-win-x64-Setup.exe";

    public static void ValidateVersion(PackageChannel channel, string version) => Parse(version, channel);

    public void Validate(PackageChannel channel)
    {
        if (Channel != channel.ToString() || Size is < 1 or > 536870912 ||
            Revision is < 0 or > 65534 || (channel != PackageChannel.Stable && Revision != 0) ||
            Sha256 is not { Length: 64 } || !Sha256.All(char.IsAsciiHexDigitUpper))
            throw new InvalidDataException("Неизвестный канал или некорректные данные установщика.");
        ValidateVersion(channel, Version);
    }

    public bool IsNewerThan(PackageChannel channel, string current, int currentRevision = 0)
    {
        Validate(channel);
        int order = Parse(Version, channel).CompareTo(Parse(current, channel));
        return order > 0 || (order == 0 && channel == PackageChannel.Stable && Revision > currentRevision);
    }

    private static System.Version Parse(string value, PackageChannel channel)
    {
        var parts = (value ?? "").Split("-beta.", StringSplitOptions.None);
        GameProject.CheckIdentity("desktop", parts[0]);
        var version = System.Version.Parse(parts[0]);
        if (channel == PackageChannel.Stable && parts.Length == 1) return version;
        if (channel == PackageChannel.ClosedBeta && parts.Length == 2 && int.TryParse(parts[1], out int beta) &&
            beta is >= 1 and <= 65534 && parts[1] == beta.ToString())
            return new(version.Major, version.Minor, version.Build, beta);
        throw new InvalidDataException("Версия приложения не соответствует каналу выпуска.");
    }
}
