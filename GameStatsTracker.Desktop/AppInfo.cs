using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace GameStatsTracker.Desktop;

public static class AppInfo
{
    public const string ProjectUrl = "https://github.com/KR04I/GameStatsTracker";
    private static readonly Assembly Desktop = typeof(AppInfo).Assembly;
    private static readonly string[] Build = Desktop.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
        .InformationalVersion.Split('+', 2);
    public static string Version => "v" + Build[0];
    public static string Copyright => Desktop.GetCustomAttribute<AssemblyCopyrightAttribute>()!.Copyright;
    public static string BuildLabel => Version + (Build.Length > 1 ? "  ·  " + Build[1][..Math.Min(8, Build[1].Length)] : "");
    public static string WindowTitle => IsBeta ? $"GameStatsTracker — CLOSED BETA · {Version}" : "GameStatsTracker";
#if GST_CLOSED_BETA
    public static bool IsBeta => true;
    public static string Agreement { get; } = Document("BETA-TERMS.md") + "\n\n" + Document("USER-AGREEMENT.md");
#else
    public static bool IsBeta => false;
    public static string Agreement { get; } = Document("USER-AGREEMENT.md");
#endif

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
