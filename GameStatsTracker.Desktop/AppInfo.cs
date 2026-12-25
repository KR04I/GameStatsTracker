using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using GameStatsTracker.Packages;

namespace GameStatsTracker.Desktop;

public static class AppInfo
{
    public const string ProjectUrl = "https://github.com/KR04I/GameStatsTracker";
    private static readonly Assembly Desktop = typeof(AppInfo).Assembly;
    private static readonly string[] Build = Desktop.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
        .InformationalVersion.Split('+', 2);
    public static string Version => "v" + Build[0];
    public static string ReleaseVersion => Build[0];
    // The public product version is x.y.z. FileVersion's fourth component only orders reissues of that version.
    public static int ReleaseRevision => Channel == PackageChannel.Stable
        ? System.Version.Parse(Desktop.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version).Revision : 0;
    public static string Copyright => Desktop.GetCustomAttribute<AssemblyCopyrightAttribute>()!.Copyright;
    public static string BuildLabel => Version + (Build.Length > 1 ? "  ·  " + Build[1][..Math.Min(8, Build[1].Length)] : "");
#if GST_DEVELOPMENT
    public static PackageChannel Channel => PackageChannel.Development;
#elif GST_CLOSED_BETA
    public static PackageChannel Channel => PackageChannel.ClosedBeta;
#else
    public static PackageChannel Channel => PackageChannel.Stable;
#endif
    public static bool IsDevelopment => Channel == PackageChannel.Development;
    public static bool IsInstalled => !IsDevelopment && GameStore.IsInstallerBuild;
    public static bool IsBeta => Channel == PackageChannel.ClosedBeta;
    public static string ChannelLabel => Channel switch
    {
        PackageChannel.Development => "DEVELOPMENT",
        PackageChannel.ClosedBeta => "CLOSED BETA",
        _ => ""
    };
    public static bool ShowBuildMark => IsDevelopment || IsBeta;
    public static bool ShowPublicVersion => Channel == PackageChannel.Stable;
    public static string WindowTitle => ShowBuildMark ? $"GameStatsTracker — {ChannelLabel} · {Version}" : $"GameStatsTracker {Version}";
    public static string VersionLabel => ShowBuildMark ? $"{ChannelLabel}  ·  {BuildLabel}" : Version;
    public static string BadgeVersion => IsDevelopment ? BuildLabel : Version;
    private static readonly string? Branch = Desktop.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GSTBranch")?.Value;
    public static string BadgeCaption => Channel switch
    {
        PackageChannel.Development => string.IsNullOrEmpty(Branch) ? "Среда разработки" : "Ветка: " + Branch,
        PackageChannel.ClosedBeta => "Тестовая версия",
        _ => ""
    };
    public static string Agreement { get; } = (IsBeta ? Document("BETA-TERMS.md") + "\n\n" : "") + Document("USER-AGREEMENT.md");

    internal static string Document(string name)
    {
        using var stream = Desktop.GetManifestResourceStream("GST." + name)
            ?? throw new InvalidDataException("Отсутствует документ: " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Trim();
    }
}

// Only a digest of the displayed terms is stored, locally. A version bump alone does not reset it.
public sealed class AgreementState(string directory)
{
    private readonly string _path = Path.Combine(directory, AppInfo.IsBeta ? "agreement-beta.sha256" : "agreement.sha256");
    private static readonly string Revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppInfo.Agreement)));

    public bool ShouldShowWelcome => !AppInfo.IsDevelopment && !IsAccepted;

    public bool IsAccepted
    {
        get
        {
            try { return File.Exists(_path) && File.ReadAllText(_path) == Revision; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public void Accept()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(_path, Revision);
    }
}
