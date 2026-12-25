using System.IO.Compression;
using System.Security.Cryptography;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Packages;

public sealed record InstalledGame(string Directory, PackageManifest Manifest)
{
    public GameProject Project => Manifest.Project;
}

public enum PackageChannel { Development, ClosedBeta, Stable }

/// <summary>Trust is provisioned separately from the feed. Only signed manifests can select executable content.</summary>
public sealed class GameStore(string root, string publicPem, string? feed, HttpClient http)
{
    public string Root { get; } = Path.GetFullPath(root);
    private string UserDataRoot { get; init; } = Path.GetFullPath(root);
    private string Cache => Path.Combine(Root, "Catalog");
    private string Games => Path.Combine(Root, "Games");
    private readonly ReleaseFeed _feed = new(feed, http);
    public bool HasFeed => _feed.Configured;
    public bool IsLocalFeed => _feed.IsLocal;
    public string? GitHubRepository => _feed.GitHub?.Repository;
    public void SetGitHubAccess(string? token) => _feed.GitHub?.SetAccess(token);
    public static bool IsInstallerBuild => OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, "updates.enabled"));
    public IReadOnlyDictionary<string, ReleaseEntry> InDevelopment { get; private init; } = new Dictionary<string, ReleaseEntry>();

    // Authoring tools use the unrestricted constructor to test unpublished packages locally.
    public static GameStore ForDistribution(string root, string publicPem, string? feed, HttpClient http, PackageChannel channel)
        => ForDistribution(root, publicPem, feed, http, channel, installer: false);

    internal static GameStore ForDistribution(string root, string publicPem, string? feed, HttpClient http, PackageChannel channel, bool installer)
    {
        // DevTools keeps the original root. A preview signed by another publisher must never
        // supply the installed version, rollback target or catalog for a distributed build.
        if (channel == PackageChannel.Development) return new(root, publicPem, feed, http);
        string packageRoot = Path.Combine(root, "Channels", channel.ToString());
        if (installer)
        {
            // A portable beta may already have installed the same version signed by a local key.
            // Keep its current/previous pointers intact, and share only personal data.
            string normalized = string.Concat(publicPem.Where(c => !char.IsWhiteSpace(c)));
            string publisher = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(normalized)))[..16];
            packageRoot = Path.Combine(packageRoot, "Setup", publisher);
        }
        var store = new GameStore(packageRoot, publicPem, feed, http)
        {
            UserDataRoot = Path.GetFullPath(root),
            InDevelopment = ReleaseEntry.Load().Where(entry => !entry.AvailableIn(channel)).ToDictionary(entry => entry.GameId)
        };
        store._feed.GitHub = GitHubReleases.Create(feed, channel, http);
        return store;
    }

    private void RequireAvailable(string id)
    {
        if (InDevelopment.TryGetValue(id, out var entry))
            throw new InvalidOperationException($"{entry.Title}: трекер в разработке и пока недоступен.");
    }

    public static GameStore Default(HttpClient http, PackageChannel channel)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker");
        var key = Path.Combine(AppContext.BaseDirectory, "publisher.pem");
        var bundled = Path.Combine(AppContext.BaseDirectory, "feed");
        bool installer = IsInstallerBuild;
        string? feed = !installer && Directory.Exists(bundled) ? bundled : Environment.GetEnvironmentVariable("GST_FEED");
        var config = Path.Combine(AppContext.BaseDirectory, "feed.txt");
        if (feed is null && File.Exists(config)) feed = File.ReadAllText(config).Trim();
        if (channel == PackageChannel.Development)
        {
            key = Environment.GetEnvironmentVariable("GST_PUBLIC_KEY") ?? key;
            string dev = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts"));
            if (!File.Exists(key)) key = Path.Combine(dev, "publisher.pem");
            if (feed is null && Directory.Exists(Path.Combine(dev, "feed"))) feed = Path.Combine(dev, "feed");
            if (feed is null && Directory.Exists(Path.Combine(dev, "release-feed"))) feed = Path.Combine(dev, "release-feed");
        }
        return ForDistribution(root, File.Exists(key) ? File.ReadAllText(key) : "", feed, http, channel, installer);
    }

    public string UserDirectory(string gameId)
    {
        GameProject.CheckIdentity(gameId, "1.0.0");
        return Path.Combine(UserDataRoot, "UserData", gameId);
    }

    private T Verify<T>(byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(publicPem)) throw new InvalidOperationException("Не настроен открытый ключ издателя publisher.pem.");
        return SignedDocument.Verify<T>(bytes, publicPem);
    }

    private static void Commit(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, data); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }

    private DistributionCatalog ParseCatalog(byte[] data)
    {
        var catalog = Verify<DistributionCatalog>(data);
        catalog.Validate();
        return catalog with { Games = catalog.Games.Where(game => !InDevelopment.ContainsKey(game.GameId)).ToArray() };
    }

    public DistributionCatalog Cached()
    {
        var path = Path.Combine(Cache, "catalog.json");
        return File.Exists(path) ? ParseCatalog(File.ReadAllBytes(path)) : new(1, []);
    }

    public async Task<DistributionCatalog> RefreshAsync(CancellationToken token)
    {
        using var data = new MemoryStream();
        await _feed.Download("catalog.json", data, DistributionCatalog.MaxBytes, token);
        byte[] bytes = data.ToArray();
        var catalog = ParseCatalog(bytes);
        Directory.CreateDirectory(Cache);
        Commit(Path.Combine(Cache, "catalog.json"), bytes);
        return catalog;
    }

    public async Task<string?> CoverAsync(GameRelease game, CancellationToken token)
    {
        RequireAvailable(game.GameId);
        if (game.CoverHash is null) return null;
        GameProject.CheckIdentity(game.GameId, game.Version);
        Directory.CreateDirectory(Cache);
        var path = Path.Combine(Cache, game.CoverName);
        if (File.Exists(path) && PackageManifest.Hash(path) == game.CoverHash) return path;
        using var data = new MemoryStream();
        await _feed.Download(game.CoverName, data, 2_097_152, token);
        byte[] bytes = data.ToArray();
        if (Convert.ToHexString(SHA256.HashData(bytes)) != game.CoverHash) throw new InvalidDataException("Ошибка обложки.");
        Commit(path, bytes);
        return path;
    }

    public IReadOnlyList<InstalledGame> Installed(Action<string> error)
    {
        var result = new List<InstalledGame>();
        if (!Directory.Exists(Games)) return result;
        foreach (var folder in Directory.EnumerateDirectories(Games))
        {
            if (InDevelopment.ContainsKey(Path.GetFileName(folder))) continue;
            if (!File.Exists(Path.Combine(folder, "current"))) continue;
            try { result.Add(Read(Path.GetFileName(folder))); }
            catch (Exception e) { error(e.Message); }
        }
        return result;
    }

    public InstalledGame Read(string id, bool checkFiles = false)
    {
        GameProject.CheckIdentity(id, "1.0.0");
        RequireAvailable(id);
        var folder = Path.Combine(Games, id);
        var version = File.ReadAllText(Path.Combine(folder, "current"));
        GameProject.CheckIdentity(id, version);
        var path = Path.Combine(folder, version);
        var manifest = Verify<PackageManifest>(File.ReadAllBytes(Path.Combine(path, PackageManifest.Name)));
        if (manifest.Project.GameId != id || manifest.Project.Version != version) throw new InvalidDataException("Подмена модуля.");
        manifest.Project.Validate();
        if (checkFiles) manifest.Validate(path);
        return new(path, manifest);
    }

    public async Task InstallAsync(GameRelease game, IProgress<int>? progress, CancellationToken token)
    {
        RequireAvailable(game.GameId);
        new DistributionCatalog(1, [game]).Validate();
        string path = await DownloadVerified(game.PackageName, game.Size, game.Sha256, progress, token);
        try { Install(path, token, game); }
        finally { File.Delete(path); }
    }

    // Separate from catalog.json so that an older SDK can still read game catalogs.
    public async Task<DesktopRelease?> FindUpdateAsync(PackageChannel channel, string version, CancellationToken token, int currentRevision = 0)
    {
        using var data = new MemoryStream();
        await _feed.Download(DesktopRelease.ManifestName, data, 32768, token);
        var release = Verify<DesktopRelease>(data.ToArray());
        return release.IsNewerThan(channel, version, currentRevision) ? release : null;
    }

    public async Task<string> DownloadUpdateAsync(DesktopRelease expected, PackageChannel channel, string version,
        IProgress<int>? progress, CancellationToken token, int currentRevision = 0)
    {
        var release = await FindUpdateAsync(channel, version, token, currentRevision);
        if (release is null || release != expected)
            throw new InvalidDataException("Выпуск изменился. Обновите каталог и повторите попытку.");
        string path = await DownloadVerified(release.InstallerName, release.Size, release.Sha256, progress, token, release.Version);
        try
        {
            string directory = Directory.CreateDirectory(Path.Combine(Root, "Updates")).FullName;
            string target = Path.Combine(directory, release.InstallerName);
            token.ThrowIfCancellationRequested();
            File.Move(path, target, true);
            return target;
        }
        finally { File.Delete(path); }
    }

    private async Task<string> DownloadVerified(string file, long size, string hash, IProgress<int>? progress, CancellationToken token,
        string? installerVersion = null)
    {
        Directory.CreateDirectory(Root);
        string path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await _feed.Download(file, output, size, token, progress, installerVersion);
            token.ThrowIfCancellationRequested();
            if (new FileInfo(path).Length != size || PackageManifest.Hash(path) != hash)
                throw new InvalidDataException("Не совпадает контрольная сумма файла.");
            return path;
        }
        catch { File.Delete(path); throw; }
    }

    private FileStream Lock()
    {
        Directory.CreateDirectory(Root);
        return new(Path.Combine(Root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public void Install(string path, CancellationToken token = default, GameRelease? expected = null)
    {
        using var exclusive = Lock();
        if (new FileInfo(path).Length > PackageManifest.MaxBytes) throw new InvalidDataException("Слишком большой пакет.");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count is < 1 or > 4097 || zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count ||
            zip.GetEntry(PackageManifest.Name) is not { Length: > 0 and <= PackageManifest.HeaderLimit } header)
            throw new InvalidDataException("Неверная структура .gstgame.");
        byte[] bytes = new byte[header.Length];
        using (var input = header.Open()) input.ReadExactly(bytes);
        var manifest = Verify<PackageManifest>(bytes);
        var p = manifest.Project;
        p.Validate();
        RequireAvailable(p.GameId);
        if (expected is not null && (expected.GameId != p.GameId || expected.Version != p.Version) || manifest.Files.Count != zip.Entries.Count - 1)
            throw new InvalidDataException("Состав пакета не совпадает с каталогом.");
        var home = Path.Combine(Games, p.GameId);
        var current = Path.Combine(home, "current");
        var target = Path.Combine(home, p.Version);
        var old = File.Exists(current) ? File.ReadAllText(current) : null;
        if (old is not null) GameProject.CheckIdentity(p.GameId, old);
        if (old is not null && Version.Parse(old) >= Version.Parse(p.Version)) throw new InvalidOperationException("Эта или более новая версия уже установлена.");
        if (Directory.Exists(home) && (File.GetAttributes(home) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Ненадёжный путь установки.");
        var staging = Path.Combine(home, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllBytes(Path.Combine(staging, PackageManifest.Name), bytes);
            long total = bytes.Length;
            byte[] buffer = new byte[81920];
            foreach (var entry in zip.Entries.Where(e => e != header))
            {
                if (!PackageManifest.Allowed(entry.FullName) || !manifest.Files.ContainsKey(entry.FullName) || entry.Length > PackageManifest.MaxBytes - total)
                    throw new InvalidDataException("Запрещённый файл: " + entry.FullName);
                total += entry.Length;
                string file = Path.Combine(staging, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var output = new FileStream(file, FileMode.CreateNew);
                using var input = entry.Open();
                long left = entry.Length;
                while (left > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int n = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (n == 0) throw new EndOfStreamException();
                    output.Write(buffer, 0, n);
                    left -= n;
                }
                if (input.ReadByte() != -1) throw new InvalidDataException("Размер записи неверен.");
            }
            manifest.Validate(staging, token);
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(staging, target);
            // Keep a single last known working version until the updated page has actually started.
            var previous = Path.Combine(home, "previous");
            string? backup = old is not null && File.Exists(previous) ? File.ReadAllText(previous) : null;
            if (backup is not null) GameProject.CheckIdentity(p.GameId, backup);
            if (old is not null && (backup is null || Version.Parse(backup) >= Version.Parse(old)))
            {
                backup = old;
                Commit(previous, System.Text.Encoding.UTF8.GetBytes(old));
            }
            Commit(current, System.Text.Encoding.UTF8.GetBytes(p.Version));
            if (old is not null && backup != old)
                TryCleanup(Path.Combine(home, old));
        }
        finally { TryCleanup(staging); }
    }

    public bool FinishActivation(string id, string version, bool success)
    {
        GameProject.CheckIdentity(id, version);
        RequireAvailable(id);
        using var exclusive = Lock();
        string home = Path.Combine(Games, id);
        string current = Path.Combine(home, "current");
        string previous = Path.Combine(home, "previous");
        if (!File.Exists(previous) || !File.Exists(current) || File.ReadAllText(current) != version) return false;
        string fallback = File.ReadAllText(previous);
        GameProject.CheckIdentity(id, fallback);
        if (Version.Parse(fallback) >= Version.Parse(version)) return false;
        if (!success)
        {
            var folder = Path.Combine(home, fallback);
            var manifest = Verify<PackageManifest>(File.ReadAllBytes(Path.Combine(folder, PackageManifest.Name)));
            if (manifest.Project.GameId != id || manifest.Project.Version != fallback) throw new InvalidDataException("Некорректная резервная версия.");
            manifest.Validate(folder);
            Commit(current, System.Text.Encoding.UTF8.GetBytes(fallback));
        }
        File.Delete(previous);
        TryCleanup(Path.Combine(home, success ? fallback : version));
        return true;
    }

    private static void TryCleanup(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Windows file lock: retry on uninstall. */ }
    }

    public void Remove(string id)
    {
        GameProject.CheckIdentity(id, "1.0.0");
        using var exclusive = Lock();
        var path = Path.Combine(Games, id);
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }
}
