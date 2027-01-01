using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStatsTracker.Core;

namespace GameStatsTracker.Desktop.Localization;

internal static class Languages
{
    internal sealed record Language(string Code, string Name, string Steam, ModelFiles? Model)
    {
        public override string ToString() => Name;
    }

    internal static readonly Language[] Options = [new("ru", "Русский", "russian", null), new("en", "English", "english", ModelFiles.English)];
    private static string _directory = "";
    private static bool _allowModels;
    private static string Settings => Path.Combine(_directory, "language.txt");
    private static TranslationWorker? _worker;
    private static Dictionary<string, string> _labels = [];
    private static readonly List<(Regex Pattern, string Format)> Templates = [];
    internal static event Action? StateChanged;
    internal static bool Loading => _worker?.Loading == true;
    internal static bool Failed => _worker?.Failed == true;
    internal static void Retry() => _worker?.Start();

    internal static void Initialize(string directory, bool allowModels = true)
    {
        _directory = directory;
        ThemeSettings.Initialize(directory);
        _allowModels = allowModels;
        LocalizedControls.Install();
        string code = "ru";
        try { if (new FileInfo(Settings) is { Exists: true, Length: <= 32 }) code = File.ReadAllText(Settings).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Activate(Options.FirstOrDefault(o => o.Code == code) ?? Options[0]);
    }

    internal static void Select(Language selected)
    {
        Directory.CreateDirectory(_directory);
        string tmp = Settings + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(tmp, selected.Code); File.Move(tmp, Settings, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
        if (TrackerLanguage.Code != selected.Code) Activate(selected);
    }

    internal static void Stop()
    {
        _worker?.Dispose();
        _worker = null;
    }

    private static void Activate(Language language)
    {
        Stop();
        Templates.Clear();
        _labels = [];
        if (language.Code != "ru")
        {
            using var json = typeof(Languages).Assembly.GetManifestResourceStream($"GST.Localization.{language.Code}.json")!;
            _labels = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            foreach (var pair in _labels.Where(x => x.Key.Contains("{0}")))
            {
                var parts = Regex.Split(pair.Key, @"\{\d+\}");
                var pattern = "^" + string.Join("(.+?)", parts.Select(Regex.Escape)) + "$";
                Templates.Add((new Regex(pattern, RegexOptions.NonBacktracking), pair.Value));
            }
        }
        if (_allowModels && language.Model is { } files)
        {
            var worker = _worker = new TranslationWorker(Path.Combine(_directory, "Translation", language.Code), files);
            worker.Changed += () =>
            {
                if (_worker != worker) return;
                StateChanged?.Invoke();
                if (!worker.Loading && !worker.Failed) LocalizedControls.Refresh();
            };
            worker.Translated += text =>
            {
                if (_worker != worker) return;
                LocalizedControls.Refresh(text);
                TrackerLanguage.NotifyTranslation(text);
            };
            worker.Start();
        }
        var culture = CultureInfo.GetCultureInfo(language.Code);
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        TrackerLanguage.Set(language.Code, language.Steam, language.Code == "ru" ? null : Translate, usePublicSteamTranslations: _allowModels);
        LocalizedControls.Refresh();
        StateChanged?.Invoke();
    }

    internal static bool HasRussian(string? text) => text is not null && (text.AsSpan().IndexOfAnyInRange('А', 'я') >= 0 || text.AsSpan().IndexOfAny('Ё', 'ё') >= 0);

    private static string Translate(string source, bool request)
    {
        if (!HasRussian(source)) return source;
        if (_labels.TryGetValue(source, out var label)) return label;
        if (source.Contains('\n') && source.Length <= 4096)
        {
            // Translate independently so a changed status line never invalidates an entire help panel.
            return string.Join('\n', source.Split('\n').Select(line => line.EndsWith('\r')
                ? Translate(line[..^1], request) + "\r" : Translate(line, request)));
        }
        if (source.Length <= 2048)
        {
            if (source.Contains(" · ", StringComparison.Ordinal) && source.Length < 512 && !source.Contains('\n'))
            {
                var pieces = source.Split(" · ");
                if (pieces.Length <= 6) return string.Join(" · ", pieces.Select(s => TranslatePart(s, request)));
            }
        }
        return TranslatePart(source, request);
    }

    private static string TranslatePart(string source, bool request)
    {
        if (!HasRussian(source)) return source;
        if (_labels.TryGetValue(source, out var label)) return label;
        // Preserve spacing and list numbering when the same title appears in several places.
        string trimmed = source.Trim();
        if (trimmed.Length != source.Length)
        {
            int start = source.IndexOf(trimmed, StringComparison.Ordinal);
            return source[..start] + TranslatePart(trimmed, request) + source[(start + trimmed.Length)..];
        }
        int prefix = source.IndexOf(". ", StringComparison.Ordinal);
        if (prefix is >= 1 and <= 3 && source.AsSpan(0, prefix).IndexOfAnyExceptInRange('0', '9') < 0)
            return source[..(prefix + 2)] + TranslateLabel(source[(prefix + 2)..], request);
        return TranslateLabel(source, request);
    }

    private static string TranslateLabel(string source, bool request)
    {
        if (_labels.TryGetValue(source, out var label)) return label;
        if (source.Length <= 2048)
        {
            foreach (var (pattern, format) in Templates)
            {
                var match = pattern.Match(source);
                if (!match.Success) continue;
                var values = match.Groups.Cast<Group>().Skip(1).Select(group => (object)group.Value).ToArray();
                if (values.Any(v => HasRussian((string)v))) continue;
                return string.Format(CultureInfo.InvariantCulture, format, values);
            }
        }
        if (source.Contains(":\\", StringComparison.Ordinal) || source.StartsWith(@"\\", StringComparison.Ordinal)) return source;
        return _worker?.Lookup(source, request) ?? source;
    }
}
