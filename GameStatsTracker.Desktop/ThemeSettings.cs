using System;
using System.IO;
using Avalonia;
using Avalonia.Styling;

namespace GameStatsTracker.Desktop;

internal static class ThemeSettings
{
    private static string _file = null!;
    internal static bool Light => Application.Current?.RequestedThemeVariant == ThemeVariant.Light;

    internal static void Initialize(string directory)
    {
        _file = Path.Combine(directory, "theme.txt");
        bool light = false;
        try { light = new FileInfo(_file) is { Exists: true, Length: <= 32 } && File.ReadAllText(_file).Trim() == "light"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Apply(light);
    }

    internal static void Select(bool light)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var tmp = _file + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(tmp, light ? "light" : "dark"); File.Move(tmp, _file, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
        Apply(light);
    }

    private static void Apply(bool light)
    {
        if (Application.Current is { } app) app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
    }
}
