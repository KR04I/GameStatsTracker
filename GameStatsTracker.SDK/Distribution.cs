using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.SDK;

public sealed record GameRelease(string GameId, string Title, string Edition, string Version,
    long Size, string Sha256, string? CoverHash)
{
    public string PackageName => $"{GameId}-{Version}.gstgame";
    public string CoverName => $"{GameId}-{Version}.jpg";
}

public sealed record DistributionCatalog(int SchemaVersion, GameRelease[] Games)
{
    public const int MaxBytes = 4_194_304;
    public void Validate()
    {
        if (SchemaVersion != 1 || Games is not { Length: <= 10000 } || Games.Any(g => g is null) || Games.Select(g => g.GameId).Distinct().Count() != Games.Length)
            throw new InvalidDataException("Повторный ID или неизвестный формат библиотеки.");
        foreach (var game in Games)
        {
            GameProject.CheckIdentity(game.GameId, game.Version);
            if (game.Size is < 1 or > PackageManifest.MaxBytes || string.IsNullOrWhiteSpace(game.Title) || game.Edition is null ||
                !ValidHash(game.Sha256) || game.CoverHash is not null && !ValidHash(game.CoverHash))
                throw new InvalidDataException("Неверная запись каталога.");
        }
    }

    private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitUpper);
}

public sealed record SignedDocument(byte[] Payload, byte[] Signature)
{
    public static T Verify<T>(byte[] bytes, string publicPem)
    {
        var doc = JsonSerializer.Deserialize<SignedDocument>(bytes, GameProject.Json) ?? throw new InvalidDataException("Документ отсутствует.");
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicPem);
        if (rsa.KeySize < 2048 || doc.Payload is null || doc.Signature is null || !rsa.VerifyData(doc.Payload, doc.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("Подпись издателя не подтверждена.");
        return JsonSerializer.Deserialize<T>(doc.Payload, GameProject.Json) ?? throw new InvalidDataException("Пустой документ.");
    }
}

public sealed record PackageManifest(GameProject Project, Dictionary<string, string> Files)
{
    public const int HeaderLimit = 32 * 1024 * 1024;
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;
    public const string Name = "manifest.json";

    public static string Hash(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    public static bool Allowed(string path) => path.Length < 160 &&
        Regex.IsMatch(path, @"\A(cover\.jpg|achievements\.json|images/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\.(png|webp|jpe?g)|BundledMaps/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\.gstmap|runtime/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\.dll)\z") &&
        !Regex.IsMatch(path, @"/(con|nul|aux|prn|com[0-9]|lpt[0-9])\.", RegexOptions.IgnoreCase);

    public void Validate(string root, CancellationToken token = default)
    {
        Project.Validate();
        if (Files.Count > 4096 || Files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Files.Count ||
            Project.Runtime is { } runtime && !Files.ContainsKey("runtime/" + runtime.Assembly) ||
            Project.Runtime is null && Files.Keys.Any(k => k.StartsWith("runtime/")))
            throw new InvalidDataException("Неверный состав пакета.");
        var mapIds = new HashSet<string>();
        var allowed = Files.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var folder in new[] { "runtime", "BundledMaps", "images" })
        {
            var sub = Path.Combine(root, folder);
            if (!Directory.Exists(sub)) continue;
            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0 ||
                Directory.EnumerateFiles(sub).Any(f => !allowed.Contains(folder + "/" + Path.GetFileName(f))))
                throw new InvalidDataException("Лишние файлы в " + folder);
        }
        foreach (var file in new[] { "achievements.json", "cover.jpg" })
            if (File.Exists(Path.Combine(root, file)) && !allowed.Contains(file)) throw new InvalidDataException("Отсутствует в манифесте: " + file);
        foreach (var (name, expected) in Files)
        {
            token.ThrowIfCancellationRequested();
            if (!Allowed(name)) throw new InvalidDataException("Недопустимый ресурс: " + name);
            string path = Path.Combine(root, name);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || Hash(path) != expected) throw new InvalidDataException("Нарушена целостность: " + name);
            if (name.EndsWith(".gstmap"))
            {
                var map = MapPackage.Load(path).Document;
                var errors = MapValidation.CheckCatalog(map, Project.Catalog, false);
                if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors.Take(4)));
                if (!mapIds.Add(map.MapId) || map.AchievementGuides.Any(g => g.AppId != Project.SteamAppId) ||
                    map.AchievementRoutes.Keys.Any(id => id != Project.SteamAppId) ||
                    map.Markers.Any(m => m.Achievement is { } a && a.AppId != Project.SteamAppId))
                    throw new InvalidDataException("Повторная карта или неверный Steam App ID.");
            }
            if (name == "achievements.json")
            {
                using var input = File.OpenRead(path);
                new AchievementGuideCatalog().Load(input);
                input.Position = 0;
                var doc = JsonSerializer.Deserialize<AchievementGuideDocument>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (doc is null || doc.AppId != Project.SteamAppId || doc.Screenshots.Values.SelectMany(x => x).Any(p => !Files.ContainsKey(p)))
                    throw new InvalidDataException("Неверные ресурсы руководств.");
            }
            if (name == "cover.jpg" && new FileInfo(path).Length > 2_097_152) throw new InvalidDataException("Обложка больше 2 МБ.");
        }
    }
}
