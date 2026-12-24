using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.SDK;

public sealed record RuntimeEntry(string Assembly, string EntryPoint);
public sealed record Relationship(string Source, string Type, string Target);
// Required = 1 implements alternatives; explicit Objects restrict the set within a kind.
public sealed record CompletionGroup(string Title, string Kind, int? Required = null,
    string[]? Objects = null, decimal? Target = null);
public sealed record CompletionProfile(string Title, CompletionGroup[] Groups);
public sealed record Section(string Kind, string Title);
public sealed record GroupProgress(string Title, int Completed, int Required, int Unknown);

// The authoring document and the runtime content share one schema. IDs are never derived from titles.
public sealed record GameProject(string GameId, string Title, string Edition, string Version, int? SteamAppId,
    GameObjectCatalog Catalog)
{
    public int SchemaVersion { get; init; } = 1;
    public int SdkVersion { get; init; } = 1;
    public RuntimeEntry? Runtime { get; init; }
    public string[] Capabilities { get; init; } = [];
    public Section[] Sections { get; init; } = [];
    public Relationship[] Relationships { get; init; } = [];
    public CompletionProfile[] Completion { get; init; } = [];

    public static readonly JsonSerializerOptions Json = new(MapJson.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static GameProject Read(string path)
    {
        if (new FileInfo(path).Length > 16_777_216) throw new InvalidDataException("Слишком большой проект.");
        return Parse(File.ReadAllText(path));
    }

    public static GameProject Parse(string json)
    {
        var project = JsonSerializer.Deserialize<GameProject>(json, Json) ?? throw new InvalidDataException("Пустой проект.");
        project.Validate();
        return project;
    }

    public static void CheckIdentity(string id, string version)
    {
        if (!Regex.IsMatch(id ?? "", @"\A[a-z0-9][a-z0-9_-]{0,79}\z") ||
            Regex.IsMatch(id!, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$") ||
            !System.Version.TryParse(version, out var v) || v.Build < 0 || v.Revision >= 0 || v.ToString() != version)
            throw new InvalidDataException("Ожидаются безопасный ID игры и версия x.y.z.");
    }

    public static string Key(GameObjectDefinition o) => $"{o.Kind}:{o.ObjectId}";

    public void Validate()
    {
        CheckIdentity(GameId, Version);
        if (SchemaVersion != 1 || SdkVersion != 1 || string.IsNullOrWhiteSpace(Title) || Edition is null || SteamAppId <= 0 ||
            Catalog?.GameId != GameId || Catalog.Version < 1 || Catalog.Objects is not { Count: <= 20000 } ||
            Sections is null || Relationships is null || Completion is null || Capabilities is null)
            throw new InvalidDataException("Несовместимая схема, SDK или каталог игры.");
        if (Runtime is not null && (!Regex.IsMatch(Runtime.Assembly ?? "", @"\A[A-Za-z0-9_-][A-Za-z0-9._-]*\.dll\z") || string.IsNullOrWhiteSpace(Runtime.EntryPoint)))
            throw new InvalidDataException("Некорректная точка входа.");
        var ids = new HashSet<string>();
        var kinds = new Dictionary<string,int>();
        var achievements = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Catalog.Objects)
        {
            if (o is null || string.IsNullOrWhiteSpace(o.Kind) || o.Kind.Contains(':') || string.IsNullOrWhiteSpace(o.ObjectId) ||
                string.IsNullOrWhiteSpace(o.Title) || !ids.Add(Key(o)) || o.TrackingMode is not ("automatic" or "manual") ||
                o.Kind == "achievement" && (SteamAppId is null || o.TrackingMode == "manual" || !achievements.Add(o.ObjectId)) ||
                o.Kind == "statistic" && o.TrackingMode == "manual")
                throw new InvalidDataException($"Недопустимый или повторный объект: {o?.Kind}:{o?.ObjectId}");
            kinds[o.Kind] = kinds.GetValueOrDefault(o.Kind) + 1;
        }
        foreach (var o in Catalog.Objects)
            if (o.Members?.Any(m => m is null || !ids.Contains(Key(m)) || Key(m) == Key(o)) == true)
                throw new InvalidDataException("Неизвестный участник группы " + Key(o));
        foreach (var link in Relationships)
            if (link is null || !ids.Contains(link.Source) || !ids.Contains(link.Target) || string.IsNullOrWhiteSpace(link.Type))
                throw new InvalidDataException("Неизвестный объект связи: " + link);
        if (Sections.Any(s => s is null || string.IsNullOrWhiteSpace(s.Title) || !kinds.ContainsKey(s.Kind)) || Sections.Select(s => s.Kind).Distinct().Count() != Sections.Length)
            throw new InvalidDataException("Неизвестный или повторный раздел.");
        foreach (var profile in Completion)
            if (profile is null || string.IsNullOrWhiteSpace(profile.Title) || profile.Groups is not { Length: > 0 } ||
                profile.Groups.Any(g => g is null || string.IsNullOrWhiteSpace(g.Title) || !kinds.TryGetValue(g.Kind, out int n) ||
                    g.Required is <= 0 || g.Required > (g.Objects?.Length ?? n) ||
                    g.Objects is not null && (g.Objects.Length == 0 || g.Objects.Distinct().Count() != g.Objects.Length ||
                        g.Objects.Any(id => !ids.Contains(g.Kind + ":" + id))) ||
                    (g.Kind == "statistic" ? g.Target is null or <= 0 : g.Target is not null)))
                throw new InvalidDataException("Неверная цель прохождения.");
    }

    public IEnumerable<string> Related(string key) => Relationships.Where(r => r.Source == key || r.Target == key)
        .Select(r => r.Source == key ? r.Target : r.Source).Distinct();

    public GameObjectStatus Resolve(GameObjectDefinition item, GameStateSnapshot? snapshot,
        IReadOnlyDictionary<string, bool?>? steam = null, decimal? target = null)
    {
        // A save can be unavailable even when Steam is online. A save must never unlock an achievement.
        if (item.Kind == "achievement")
            return steam?.GetValueOrDefault(item.ObjectId) switch
            {
                true => GameObjectStatus.Completed,
                false => GameObjectStatus.Available,
                _ => GameObjectStatus.Unknown
            };
        if (snapshot?.GameId != GameId || snapshot.Availability != StatisticsAvailability.Ready || snapshot.CatalogVersion != Catalog.Version)
            return GameObjectStatus.Unknown;
        if (target is decimal goal)
        {
            var value = snapshot.Statistics.GetValueOrDefault(item.ObjectId);
            return value is null ? GameObjectStatus.Unknown : value >= goal ? GameObjectStatus.Completed : GameObjectStatus.Available;
        }
        return snapshot.Objects.GetValueOrDefault(new(item.Kind, item.ObjectId), GameObjectStatus.Unknown);
    }

    public IEnumerable<GroupProgress> Evaluate(CompletionProfile profile, GameStateSnapshot? snapshot,
        IReadOnlyDictionary<string, bool?>? steam = null)
    {
        foreach (var group in profile.Groups)
        {
            var filter = group.Objects?.ToHashSet();
            var statuses = Catalog.Objects.Where(o => o.Kind == group.Kind && (filter is null || filter.Contains(o.ObjectId)))
                .Select(o => Resolve(o, snapshot, steam, group.Target)).ToArray();
            int target = group.Required ?? statuses.Length;
            yield return new(group.Title, Math.Min(target, statuses.Count(s => s == GameObjectStatus.Completed)), target, statuses.Count(s => s == GameObjectStatus.Unknown));
        }
    }
}

public interface IGameModule : IDisposable
{
    string GameId { get; }
    void Start(GameContext context);
}

public sealed record GameContext(GameProject Project, string GameDirectory, string UserDataDirectory,
    GameObjectStateStore States, Action Back, Action<string> Log)
{
    // GameDirectory belongs to the signed tracker. Never load module code or assets from the user's game.
    public GameFolders Folders { get; init; } = new(null, null);
}

public sealed record GameFolders(string? Installation, string? Saves);

/// <summary>Optional for manual trackers and older modules. All paths in the profile are relative.</summary>
public interface IGameFolderProvider
{
    GameFolderProfile FolderProfile { get; }
}

public sealed record GameFolderProfile(string[] InstallNames, string Executable, string[] RequiredFiles,
    string DocumentsSubfolder, string SavePattern, string[] LocalSaveFolders, Func<string, bool> IsSave,
    bool HasProfiles = false);
