using System.Text.Json;
using GameStatsTracker.SDK;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.BioShock;

void Write(string module, GameProject game)
{
    // One-time import of the original guides. After migration the .gstproj belongs to the author.
    var root = $"Modules/{module}/Project";
    var guides = JsonSerializer.Deserialize<AchievementGuideDocument>(File.ReadAllText(Path.Combine(root, "achievements.json")), GameProject.Json)!;
    var objects = game.Catalog.Objects.ToList();
    var edges = new HashSet<Relationship>();
    var achievements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var definition in guides.Definitions.Values)
        achievements[definition.Id] = definition.Title;
    foreach (var id in guides.Achievements.Keys) achievements.TryAdd(id, id);
    void LinkMission(string mission, string achievement)
    {
        string kind = objects.Any(o => o.Kind == "mission" && o.ObjectId == mission) ? "mission" : "quest";
        if (!objects.Any(o => o.Kind == kind && o.ObjectId == mission))
            objects.Add(new(kind, mission, mission));
        edges.Add(new($"{kind}:{mission}", "Связано с достижением", "achievement:" + achievement));
    }
    foreach (var (id, missions) in guides.MissionLinks)
        foreach (var mission in missions) LinkMission(mission, id);
    foreach (var (id, goal) in guides.StatisticLinks)
        edges.Add(new("statistic:" + goal.StatisticId, "Счётчик достижения", "achievement:" + id));
    foreach (var map in new BundledMapCatalog(root).List(game.GameId))
    {
        foreach (var guide in map.Project.Document.AchievementGuides)
        {
            achievements[guide.Id] = guide.Title;
            foreach (var mission in guide.MissionIds) LinkMission(mission, guide.Id);
        }
        foreach (var marker in map.Project.Document.Markers)
            if (marker.Achievement is { } a) achievements[a.Id] = a.Title;
    }
    foreach (var (id, title) in achievements)
        objects.Add(new("achievement", id, string.IsNullOrWhiteSpace(title) ? id : title));
    game = game with
    {
        Catalog = game.Catalog with { Objects = objects },
        Relationships = edges.ToArray(),
        Sections = [.. game.Sections, new("achievement", "Достижения Steam")],
        Completion = [.. game.Completion, new("Steam", [new("Достижения из каталога", "achievement")])]
    };
    game.Validate();
    string path = Path.Combine(root, "game.gstproj");
    if (args is ["--output", var output])
    {
        Directory.CreateDirectory(output);
        path = Path.Combine(output, module + ".gstproj");
    }
    if (File.Exists(path)) throw new IOException("Refusing to overwrite edited project: " + path);
    File.WriteAllText(path, JsonSerializer.Serialize(game, new JsonSerializerOptions(GameProject.Json) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
var gta = Gta3DeObjectCatalog.Create();
gta = gta with { Objects = [..gta.Objects, ..Gta3DeStatisticCatalog.All.Select(s => new GameObjectDefinition("statistic",s.Id,s.Name))] };
Write("Gta3De", new(gta.GameId, "Grand Theft Auto III", "Definitive Edition", "1.0.0", 1546970, gta)
{
    Runtime = new("GST.Gta3De.dll", "GameStatsTracker.Desktop.ViewModels.GtaModule"),
    Capabilities = ["maps", "steam", "save", "live", "missions", "statistics"],
    Sections = [new("hidden-package", "Спрятанные пакеты"), new("mission", "Миссии")],
    Completion = [new("Прогресс", [new("Пакеты", "hidden-package"), new("Миссии", "mission")])]
});
Write("BioShock", new(BioShockGame.Id, "BioShock", "Legacy Edition", "1.0.0", BioShockGame.SteamAppId, BioShockGame.CreateCatalog())
{
    Runtime = new("GST.BioShock.dll", "GameStatsTracker.Desktop.Views.BioShockModule"),
    Capabilities = ["maps", "steam", "save", "live", "missions"],
    Sections = [new("audio-diary", "Аудиодневники")],
    Completion = [new("Прогресс", [new("Аудиодневники", "audio-diary")])]
});
