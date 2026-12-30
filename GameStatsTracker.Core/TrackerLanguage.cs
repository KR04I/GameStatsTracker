namespace GameStatsTracker.Core;

/// <summary>Shared by the shell, SDK and loaded game pages. The editor defaults to the source language.</summary>
public static class TrackerLanguage
{
    public static string Code { get; private set; } = "ru";
    public static string SteamName { get; private set; } = "russian";
    public static bool UsePublicSteamTranslations { get; private set; }
    public static event Action? Changed;
    public static event Action<string?>? TranslationReady;
    public static void NotifyTranslation(string? source) => TranslationReady?.Invoke(source);
    private static Func<string, bool, string>? _translate;

    public static void Set(string code, string steamName, Func<string, bool, string>? translate, bool usePublicSteamTranslations = false)
    {
        if (code.Length is < 2 or > 12 || !code.All(char.IsAsciiLetterLower) ||
            steamName.Length is < 2 or > 32 || !steamName.All(char.IsAsciiLetterLower)) throw new ArgumentException(nameof(code));
        Code = code;
        SteamName = steamName;
        UsePublicSteamTranslations = usePublicSteamTranslations && code != "ru";
        _translate = translate;
        Changed?.Invoke();
    }

    // Lookup-only mode keeps filtering and sorting large catalogs from scheduling translations on every keystroke.
    public static string Text(string source, bool request = true) => _translate?.Invoke(source, request) ?? source;
}
