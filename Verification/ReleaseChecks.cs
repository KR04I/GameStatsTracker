using System.Security.Cryptography;
using GameStatsTracker.Packages;
using GameStatsTracker.Publishing;
using GameStatsTracker.SDK;

internal static class ReleaseChecks
{
    private sealed class Assets(string feed) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.GetLeftPart(UriPartial.Authority) != "https://github.test") throw new InvalidOperationException(uri.ToString());
            var name = uri.Segments.Last();
            Requested.Add(name);
            return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(Path.Combine(feed, name))) });
        }
    }

    public static async Task Run(string root, string feed, RSA key, Action<bool, string> check)
    {
        const PackageChannel beta = PackageChannel.ClosedBeta;
        const string old = "0.1.0-beta.9", next = "0.1.0-beta.10";
        var assets = new Assets(feed);
        using var http = new HttpClient(assets);
        string profile = Path.Combine(root, "web");
        string pem = key.ExportSubjectPublicKeyInfoPem();
        var store = GameStore.ForDistribution(profile, pem, "https://github.test/releases/latest/download", http, beta, installer: true);
        var portable = GameStore.ForDistribution(profile, pem, feed, http, beta);
        var samePublisher = GameStore.ForDistribution(profile, pem.ReplaceLineEndings("\r\n") + "\n", feed, http, beta, installer: true);
        check(portable.Root != store.Root && samePublisher.Root == store.Root &&
            portable.UserDirectory("gta3-de") == store.UserDirectory("gta3-de"), "Setup keeps portable packages separate and shares user data");
        string setup = Path.Combine(feed, DesktopRelease.FileName(next));
        File.WriteAllText(setup, "installer fixture");
        var signed = Publisher.SignDesktop(feed, beta, next, key);
        var catalog = await store.RefreshAsync(default);
        foreach (var game in catalog.Games) await store.CoverAsync(game, default);
        var update = await store.FindUpdateAsync(beta, old, default);
        var expectedIds = new[] { "gta3-de", "bioshock-legacy" }.Except(store.InDevelopment.Keys);
        check(update == signed && catalog.Games.Select(g => g.GameId).ToHashSet().SetEquals(expectedIds) &&
            assets.Requested.All(n => n.EndsWith(".json") || n.EndsWith(".jpg")) &&
            !Directory.Exists(Path.Combine(store.Root, "Games")), "Library downloads only signed metadata and covers");
        var gta = catalog.Games.Single(g => g.GameId == "gta3-de");
        await store.InstallAsync(gta, null, default);
        check(assets.Requested.Where(n => n.EndsWith(".gstgame")).SequenceEqual([gta.PackageName]) &&
            store.Installed(_ => { }).Single().Project.GameId == gta.GameId, "Selecting GTA III downloads only GTA III");
        check(await store.FindUpdateAsync(beta, next, default) is null &&
            await store.FindUpdateAsync(beta, "0.2.0-beta.1", default) is null, "No repeated update or downgrade");
        var stable = signed with { Channel = "Stable", Version = "1.10.0" };
        check(stable.IsNewerThan(PackageChannel.Stable, "1.9.0"), "Stable versions compare numerically");
        static async Task<bool> Reject(Func<Task> action)
        {
            try { await action(); return false; }
            catch (InvalidDataException) { return true; }
        }
        check(await Reject(() => store.FindUpdateAsync(PackageChannel.Stable, "0.1.0", default)), "Cross-channel installer refused");
        using var foreign = RSA.Create(2048);
        var other = GameStore.ForDistribution(profile, foreign.ExportSubjectPublicKeyInfoPem(), feed, http, beta, installer: true);
        check(other.Root != store.Root && !other.Installed(_ => { }).Any(), "A different publisher cannot block the same game version");
        Publisher.SignDesktop(feed, beta, next, foreign);
        check(await Reject(() => store.DownloadUpdateAsync(signed, beta, old, null, default)) &&
            !assets.Requested.Contains(signed.InstallerName), "Installer signature checked before download");
        Publisher.SignDesktop(feed, beta, next, key);
        File.WriteAllText(setup, "installer fixturE");
        check(await Reject(() => store.DownloadUpdateAsync(signed, beta, old, null, default)) &&
            !Directory.EnumerateFiles(store.Root, "*.part").Any() && !Directory.Exists(Path.Combine(store.Root, "Updates")),
            "Same-length modified installer rejected before staging");
        File.WriteAllText(setup, "installer fixture");
        var verified = await store.DownloadUpdateAsync(signed, beta, old, null, default);
        check(PackageManifest.Hash(verified) == signed.Sha256 && store.Read(gta.GameId, true).Project.Version == gta.Version,
            "Verified update staged separately from installed modules");
        var insecure = new ReleaseFeed("http://github.test", http);
        check(await Reject(() => insecure.Download("catalog.json", Stream.Null, 1024, default)), "Plain HTTP refused");
        await GitHubReleaseChecks.Run(root, feed, pem, old, signed, check);
        const PackageChannel production = PackageChannel.Stable;
        const string version = "0.1.0";
        var revised = Path.Combine(root, "same-version");
        var dir = Directory.CreateDirectory(Path.Combine(revised, "assets")).FullName;
        var metadata = Directory.CreateDirectory(Path.Combine(revised, "feed")).FullName;
        var path = Path.Combine(dir, DesktopRelease.FileName(version));
        File.WriteAllText(path, "v0.1.0 first package");
        var first = Publisher.SignDesktop(dir, production, version, key, 1);
        File.WriteAllText(path, "v0.1.0 second package");
        var second = Publisher.SignDesktop(dir, production, version, key, 2);
        var local = GameStore.ForDistribution(profile, pem, dir, http, production, installer: true);
        check(await local.FindUpdateAsync(production, version, default, 1) == second &&
            await local.FindUpdateAsync(production, version, default, 2) is null &&
            await local.FindUpdateAsync(production, version, default, 3) is null &&
            await local.FindUpdateAsync(production, "0.1.1", default, 1) is null,
            "Reissue updates only older revisions of the same release, without downgrade or loop");
        check((second with { Version = "0.1.1", Revision = 1 }).IsNewerThan(production, version, 65534) &&
            first.InstallerName == second.InstallerName && first.Sha256 != second.Sha256,
            "Patch numbers take precedence over internal revision; replacement keeps public filename");
        check(await Reject(() => local.DownloadUpdateAsync(first, production, version, null, default, 1)) &&
            await Reject(() => local.DownloadUpdateAsync(second, production, version, null, default, 2)),
            "Outdated update prompt and identical revision are refused at download time");
        var replacement = await local.DownloadUpdateAsync(second, production, version, null, default, 1);
        check(PackageManifest.Hash(replacement) == second.Sha256, "Same-version setup is verified and staged");
        File.Move(Path.Combine(dir, DesktopRelease.ManifestName), Path.Combine(metadata, DesktopRelease.ManifestName));
        check(Publisher.VerifyDesktop(revised, production, version, pem) == second, "Publisher verifies revision and installer together");
        File.AppendAllText(path, "modified");
        check(await Reject(() => Task.FromResult(Publisher.VerifyDesktop(revised, production, version, pem))) &&
            await Reject(() => Task.FromResult((second with { Revision = -1 }).IsNewerThan(production, version))) &&
            await Reject(() => Task.FromResult((second with { Revision = 65535 }).IsNewerThan(production, version))),
            "Publisher catches installer tampering and client rejects invalid revisions");
        var custom = Path.Combine(root, "Мои игры", "GST (Beta)");
        var start = GameStatsTracker.Desktop.ViewModels.MainWindowViewModel.UpdateInstaller(verified, custom + Path.DirectorySeparatorChar);
        check(start.ArgumentList.Last() == "/DIR=" + custom && start.FileName == verified && !start.UseShellExecute,
            "Updater preserves custom path as one argument, even with spaces and Unicode");
    }
}
