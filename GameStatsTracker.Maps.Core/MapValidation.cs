using System.Text.RegularExpressions;
using System.Diagnostics.CodeAnalysis;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Core.Steam;

namespace GameStatsTracker.Maps.Core;

public static partial class MapValidation
{
    public static void Validate(MapProject project)
    {
        var map = project.Document;
        if (map.SchemaVersion != 1) Fail("Неподдерживаемая версия формата карты.");
        if (map.ContentVersion < 1 || !IdPattern().IsMatch(map.GameId ?? "") || !IdPattern().IsMatch(map.MapId ?? ""))
            Fail("Укажите корректные GameId, MapId и положительную версию содержимого.");
        if (string.IsNullOrWhiteSpace(map.Title) || map.Title.Length > 200) Fail("Название карты: от 1 до 200 символов.");
        if (map.Categories is null || map.Markers is null || map.Categories.Count > 200 || map.Markers.Count > 10000)
            Fail("Некорректное количество категорий или маркеров.");
        RequireAsset(project, map.BaseImage);
        if (map.AchievementGuides is null || map.AchievementGuides.Count > 5000)
            Fail("Некорректный каталог достижений карты.");
        if (map.AchievementRoutes is null || map.AchievementRoutes.Count > 50) Fail("Некорректные маршруты карты.");
        foreach (var (appId, routes) in map.AchievementRoutes)
        {
            if (appId <= 0 || routes is null) Fail("Некорректный AppID маршрута.");
            routes.Validate();
        }
        var achievementIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var guide in map.AchievementGuides!)
        {
            if (guide is null || guide.AppId <= 0 || string.IsNullOrWhiteSpace(guide.Id) || guide.Id.Length > 160 ||
                !achievementIds.Add(guide.AppId + ":" + guide.Id) || string.IsNullOrWhiteSpace(guide.Title) || guide.Title.Length > 200 ||
                guide.Description is null || guide.Description.Length > 20000 || guide.Guide is null || guide.Guide.Length > 20000 ||
                guide.Screenshots is null || guide.Screenshots.Count > 20 || guide.MissionIds is null || guide.MissionIds.Count > 500 ||
                guide.MissionIds.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 160) ||
                guide.Statistic is { } stat && (string.IsNullOrWhiteSpace(stat.StatisticId) || stat.StatisticId.Length > 160 || stat.Target <= 0))
                Fail("Некорректное руководство достижения, связи или цель статистики.");
            if (guide.Tags is not null && !AchievementTag.AreValid(guide.Tags))
                Fail($"Некорректные или повторяющиеся теги достижения {guide.Id}.");
            if (guide.Icon is not null) RequireAsset(project, guide.Icon);
            foreach (string image in guide.Screenshots) RequireAsset(project, image);
        }
        if (map.ImageLayers is null || map.ImageLayers.Count > 100) Fail("Допускается не более 100 изображений.");
        var layerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in map.ImageLayers!)
        {
            if (layer is null || layer.Id is null || !IdPattern().IsMatch(layer.Id) || !layerIds.Add(layer.Id) ||
                string.IsNullOrWhiteSpace(layer.Title) || layer.Title.Length > 200 ||
                !double.IsFinite(layer.U) || !double.IsFinite(layer.V) || Math.Abs(layer.U) > 1000 || Math.Abs(layer.V) > 1000 ||
                !double.IsFinite(layer.Width) || !double.IsFinite(layer.Height) || layer.Width is <= 0 or > 1000 || layer.Height is <= 0 or > 1000)
                Fail("Некорректный слой изображения.");
            RequireAsset(project, layer.Asset);
        }
        var categories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in map.Categories!)
        {
            if (category is null || category.Id is null || !IdPattern().IsMatch(category.Id) || !categories.Add(category.Id) ||
                string.IsNullOrWhiteSpace(category.Title) || category.Title.Length > 100 ||
                !ColorPattern().IsMatch(category.Color ?? "") || string.IsNullOrWhiteSpace(category.Symbol) || category.Symbol.Length > 8)
                Fail("Некорректная или повторная категория (ID, название, #RRGGBB, символ). ");
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var bindings = new HashSet<GameObjectKey>();
        foreach (var marker in map.Markers!)
        {
            if (marker is null || marker.Id is null || !IdPattern().IsMatch(marker.Id) || !ids.Add(marker.Id) ||
                !categories.Contains(marker.CategoryId ?? "") || string.IsNullOrWhiteSpace(marker.Title) || marker.Title.Length > 200 ||
                marker.Description is null || marker.Description.Length > 20000 || !double.IsFinite(marker.U) ||
                !double.IsFinite(marker.V) || Math.Abs(marker.U) > 1000 || Math.Abs(marker.V) > 1000 ||
                (map.ImageLayers.Count == 0 && (marker.U is < 0 or > 1 || marker.V is < 0 or > 1)) ||
                marker.Screenshots is null || marker.Screenshots.Count > 20)
                Fail("Некорректный маркер: ID, категория, координаты, текст или изображения.");
            foreach (var image in marker.Screenshots!) RequireAsset(project, image);
            if (marker.Icon is not null) RequireAsset(project, marker.Icon);
            if (marker.Achievement is { } achievement && (achievement.AppId <= 0 ||
                string.IsNullOrWhiteSpace(achievement.Id) || achievement.Id.Length > 160 ||
                string.IsNullOrWhiteSpace(achievement.Title) || achievement.Title.Length > 200 ||
                achievement.Description is null || achievement.Description.Length > 20000))
                Fail("Некорректная привязка достижения Steam.");
            if (marker.Binding is { } binding &&
                (binding.Kind is null || !IdPattern().IsMatch(binding.Kind) || string.IsNullOrWhiteSpace(binding.ObjectId) ||
                 binding.ObjectId.Length > 160 || binding.CatalogVersion < 1 || !bindings.Add(new(binding.Kind, binding.ObjectId))))
                Fail("Некорректная или дублирующая привязка синхронизации.");
            if (marker.Binding is { Members: { } members } group)
            {
                if (members.Count is < 1 or > 200 || group.Title?.Length > 200 ||
                    members.Any(m => m is null || !IdPattern().IsMatch(m.Kind ?? "") || string.IsNullOrWhiteSpace(m.ObjectId) ||
                        m.ObjectId.Length > 160 || string.IsNullOrWhiteSpace(m.Title) || m.Title.Length > 200) ||
                    members.Select(m => new GameObjectKey(m.Kind, m.ObjectId)).Distinct().Count() != members.Count)
                    Fail("Некорректный состав группы маркера.");
            }
        }
    }

    public static IReadOnlyList<string> CheckCatalog(MapDocument map, GameObjectCatalog catalog, bool requireComplete)
    {
        var errors = new List<string>();
        if (map.GameId != catalog.GameId) return ["Каталог относится к другой игре."];
        var keys = catalog.Objects.Select(o => new GameObjectKey(o.Kind, o.ObjectId)).ToHashSet();
        var used = new HashSet<GameObjectKey>();
        foreach (var marker in map.Markers)
            if (marker.Binding is { } binding)
            {
                var key = new GameObjectKey(binding.Kind, binding.ObjectId);
                var definition = catalog.Objects.FirstOrDefault(o => o.Kind == binding.Kind && o.ObjectId == binding.ObjectId);
                if (binding.CatalogVersion != catalog.Version || !keys.Contains(key))
                    errors.Add($"{marker.Title}: неизвестный объект или версия каталога.");
                if (definition is not null && !(definition.Members ?? []).Select(m => (m.Kind, m.ObjectId))
                    .SequenceEqual((binding.Members ?? []).Select(m => (m.Kind, m.ObjectId))))
                    errors.Add($"{marker.Title}: состав группы не соответствует каталогу. Выберите привязку заново.");
                if (!used.Add(key)) errors.Add($"Повторная привязка: {binding.Kind}/{binding.ObjectId}.");
                foreach (var member in binding.Members ?? []) used.Add(new(member.Kind, member.ObjectId));
            }
        if (requireComplete)
            foreach (var missing in catalog.Objects.Where(o => o.Members is null && !used.Contains(new(o.Kind, o.ObjectId))))
                errors.Add($"Не размещён: {missing.Title}.");
        return errors;
    }

    public static bool IsAssetPath(string? path) => path is { Length: > 7 and < 180 } &&
        path.StartsWith("assets/", StringComparison.Ordinal) && !path.Contains('\\') &&
        path.Split('/').All(p => p.Length > 0 && p != "." && p != ".." && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) &&
        new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static void RequireAsset(MapProject project, string path)
    {
        if (!IsAssetPath(path) || !project.Assets.ContainsKey(path)) Fail($"Отсутствует или недопустим ресурс: {path}.");
        ImageAsset.Validate(project.GetAsset(path));
    }

    [DoesNotReturn] private static void Fail(string message) => throw new InvalidDataException(message);
    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,79}$", RegexOptions.CultureInvariant)] private static partial Regex IdPattern();
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)] private static partial Regex ColorPattern();
}
