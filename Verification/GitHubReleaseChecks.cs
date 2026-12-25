using System.Net;
using System.Net.Http.Json;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Packages;
using GameStatsTracker.SDK;

internal static class GitHubReleaseChecks
{
    private const string Repo = "example/tracker";
    private const string Api = "https://api.github.com/repos/" + Repo + "/releases";
    private const string Downloads = "https://github.com/" + Repo + "/releases/download/";
    private const string CatalogTag = "gst-feed-beta-0002";
    private const string TestAccess = "github_pat_fixture";

    // Serve real signed test packages through the two GitHub URL formats. No live credentials or network.
    private sealed class Repository(string folder, DesktopRelease update) : HttpMessageHandler
    {
        private readonly Dictionary<long, string> _files = Directory.GetFiles(folder)
            .Select((path, index) => (id: 100L + index, name: Path.GetFileName(path)))
            .ToDictionary(item => item.id, item => item.name);

        public bool Private { get; set; }
        public bool Stable { get; set; }
        public bool RateLimited { get; set; }
        public int Lists { get; private set; }
        public List<string> Files { get; } = [];

        private object Release(string tag, int day, bool installer = false) => new
        {
            draft = false, prerelease = true, tag_name = tag, id = day,
            published_at = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero),
            assets = _files.Where(x => (x.Value == update.InstallerName) == installer)
                .Select(x => new { id = x.Key, name = x.Value, state = "uploaded" })
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(Respond(request));

        private HttpResponseMessage Respond(HttpRequestMessage request)
        {
            string url = request.RequestUri!.AbsoluteUri;
            var access = request.Headers.Authorization;
            bool api = url.StartsWith(Api, StringComparison.Ordinal);
            if (request.Method != HttpMethod.Get || api && request.Headers.UserAgent.Count == 0 ||
                access is not null && (!api || !Private)) throw new InvalidOperationException("Unexpected GitHub request or credentials.");
            if (RateLimited)
            {
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
                response.Headers.Add("X-RateLimit-Remaining", "0");
                return response;
            }
            if (Private && access is null) return new(HttpStatusCode.NotFound);
            if (Private && (access?.Scheme != "Bearer" || access.Parameter != TestAccess)) return new(HttpStatusCode.Unauthorized);
            if (url == Api + "?per_page=30&page=1")
            {
                Lists++;
                return new() { Content = JsonContent.Create(new object[]
                {
                    new { draft = true }, new { draft = false, prerelease = false },
                    Release("gst-feed-beta-0001", 1), Release("gst-feed-beta-invalid", 6),
                    Release("gst-feed-stable-0001", 4), Release(CatalogTag, 2), Release("v" + update.Version, 3, true)
                }) };
            }
            if (Private && url == Api + "/tags/v" + update.Version)
                return new() { Content = JsonContent.Create(Release("v" + update.Version, 3, true)) };

            string name;
            if (Private)
            {
                if (!url.StartsWith(Api + "/assets/", StringComparison.Ordinal) ||
                    request.Headers.Accept.Single().MediaType != "application/octet-stream")
                    throw new InvalidOperationException("Expected authenticated release asset request.");
                name = _files[long.Parse(request.RequestUri.Segments.Last())];
            }
            else
            {
                name = request.RequestUri.Segments.Last();
                string tag = name == update.InstallerName ? "v" + update.Version : Stable ? "gst-feed-stable-0001" : CatalogTag;
                if (url != Downloads + tag + "/" + name || !_files.ContainsValue(name))
                    throw new InvalidOperationException("Unexpected public download: " + url);
            }
            Files.Add(name);
            return new() { Content = new StreamContent(File.OpenRead(Path.Combine(folder, name))) };
        }
    }

    public static async Task Run(string root, string feed, string pem, string old, DesktopRelease update, Action<bool, string> check)
    {
        const PackageChannel beta = PackageChannel.ClosedBeta;
        var repo = new Repository(feed, update) { Private = true };
        using var client = new HttpClient(repo);
        var store = GameStore.ForDistribution(Path.Combine(root, "github"), pem, Api, client, beta, installer: true);
        check(store.GitHubRepository == Repo && GitHubReleases.Create(Api + "/other", beta, client) is null &&
            GitHubReleases.Create(Api.Replace("github.com", "github.com.example.org"), beta, client) is null,
            "GitHub access is restricted to the exact repository API");
        using (var model = new MainWindowViewModel(store))
        {
            await model.InitializeAsync();
            check(model.NeedsGitHubAccess && repo.Files.Count == 0, "Private beta offers access only after anonymous request fails");
            await model.ConnectGitHubAsync("github_pat_rejected");
            check(model.NeedsGitHubAccess && !model.LogsText.Contains("github_pat_") && !model.Status.Contains("github_pat_"),
                "A rejected session does not disclose credentials");
            await model.ConnectGitHubAsync(TestAccess);
            check(!model.NeedsGitHubAccess && model.Games.Count == 2 && repo.Lists == 1 &&
                repo.Files.All(f => f.EndsWith(".json") || f.EndsWith(".jpg")), "Private catalog fetches metadata and covers only");
            var gta = store.Cached().Games.Single(g => g.GameId == "gta3-de");
            await store.InstallAsync(gta, null, default);
            check(repo.Files.Where(f => f.EndsWith(".gstgame")).SequenceEqual([gta.PackageName]) &&
                store.Read(gta.GameId, true).Project.Version == gta.Version, "Private GitHub downloads only the selected game");
            var setup = await store.DownloadUpdateAsync(update, beta, old, null, default);
            check(PackageManifest.Hash(setup) == update.Sha256 && repo.Lists == 1 && client.DefaultRequestHeaders.Authorization is null,
                "Private update resolves Setup by version, separate from the pinned catalog");
        }
        repo.Private = false;
        repo.Files.Clear();
        // Exercise a fresh download even when only one tracker is available in this channel.
        store.Remove("gta3-de");
        var catalog = await store.RefreshAsync(default);
        var game = catalog.Games.Single(g => g.GameId == "gta3-de");
        await store.InstallAsync(game, null, default);
        var verified = await store.DownloadUpdateAsync(update, beta, old, null, default);
        check(repo.Files.SequenceEqual(["catalog.json", game.PackageName, "desktop.json", update.InstallerName]) &&
            repo.Lists == 2 && store.Installed(_ => { }).Single().Project.GameId == game.GameId && PackageManifest.Hash(verified) == update.Sha256,
            "Opening the same repository enables direct public downloads without credentials or rebuilding");
        repo.Stable = true;
        var stable = GameStore.ForDistribution(Path.Combine(root, "github"), pem, Api, client, PackageChannel.Stable);
        var publicCatalog = await stable.RefreshAsync(default);
        check(publicCatalog.Games.All(game => !stable.InDevelopment.ContainsKey(game.GameId)) && repo.Lists == 3,
            "Stable selects its own feed tag in the same repository and filters beta-only games");
        repo.Private = true;
        using var closedStable = new MainWindowViewModel(stable);
        await closedStable.InitializeAsync();
        check(!closedStable.NeedsGitHubAccess, "Stable never requests a private token");
        repo.Private = false;
        repo.RateLimited = true;
        using var limited = new MainWindowViewModel(GameStore.ForDistribution(Path.Combine(root, "limited"), pem, Api, client, beta));
        await limited.InitializeAsync();
        check(!limited.NeedsGitHubAccess && limited.Status.Contains("ограничил"), "GitHub rate limits do not prompt for a token");
    }
}
