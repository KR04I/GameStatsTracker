using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStatsTracker.Packages;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Publishing;

/// <summary>Local previews use the regular verified installer, but never write to the shared feed.</summary>
public static class TrackerDelivery
{
    public static GameRelease RunLocal(string projectFile, string artifacts, bool publish, bool installRelease = false)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker");
        using var http = new HttpClient();
        using var key = RSA.Create();
        key.ImportFromPem(File.ReadAllText(Path.Combine(artifacts, "local-only.pem")));
        string pem = File.ReadAllText(Path.Combine(artifacts, "publisher.pem"));
        using var publisher = RSA.Create();
        publisher.ImportFromPem(pem);
        if (!key.ExportSubjectPublicKeyInfo().SequenceEqual(publisher.ExportSubjectPublicKeyInfo()))
            throw new InvalidDataException("Локальный ключ не соответствует publisher.pem.");
        var store = new GameStore(root, pem, null, http);
        return Deliver(projectFile, Path.Combine(artifacts, "feed"), key, publish, store, installRelease);
    }

    public static GameRelease Deliver(string projectFile, string feed, RSA key, bool publish, GameStore? store = null,
        bool installRelease = false)
    {
        if ((!publish || installRelease) && store is null) throw new ArgumentNullException(nameof(store));
        projectFile = Path.GetFullPath(projectFile);
        if (new FileInfo(projectFile).Length > 16_777_216) throw new InvalidDataException("Слишком большой проект.");
        string original = File.ReadAllText(projectFile);
        var project = GameProject.Parse(original);
        var version = Version.Parse(project.Version);
        void Include(string candidate)
        {
            var other = Version.Parse(candidate);
            if (other > version) version = other;
        }
        if (publish) Directory.CreateDirectory(feed);
        using var gate = publish ? new FileStream(Path.Combine(feed, ".publish.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose) : null;
        var index = Path.Combine(feed, "catalog.json");
        if (File.Exists(index))
        {
            var current = SignedDocument.Verify<DistributionCatalog>(File.ReadAllBytes(index), key.ExportSubjectPublicKeyInfoPem());
            current.Validate();
            if (current.Games.FirstOrDefault(g => g.GameId == project.GameId) is { } release) Include(release.Version);
        }
        if (store is not null && File.Exists(Path.Combine(store.Root, "Games", project.GameId, "current")))
            Include(store.Read(project.GameId).Project.Version);

        var next = project with { Version = new Version(version.Major, version.Minor, checked(version.Build + 1)).ToString() };
        if (!publish)
        {
            var local = Directory.CreateTempSubdirectory("gst-preview-");
            try
            {
                var preview = Publisher.Pack(projectFile, local.FullName, key, next);
                store!.Install(Path.Combine(local.FullName, preview.PackageName), expected: preview);
                return preview;
            }
            finally { local.Delete(true); }
        }

        // Publish the signed index last. Keep the original authoring document on any validation or signing error.
        var document = JsonNode.Parse(original)!.AsObject();
        document["version"] = next.Version;
        var options = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var temporary = projectFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backup = temporary + ".bak";
        bool changed = false;
        GameRelease published;
        try
        {
            File.WriteAllText(temporary, document.ToJsonString(options));
            published = Publisher.Pack(projectFile, feed, key, next, () =>
            {
                if (File.ReadAllText(projectFile) != original)
                    throw new IOException("Проект изменён на диске. Откройте его заново.");
                File.Replace(temporary, projectFile, backup);
                changed = true;
            });
        }
        catch
        {
            if (changed) File.Move(backup, projectFile, true);
            throw;
        }
        finally { File.Delete(temporary); }
        File.Delete(backup);
        if (installRelease) store!.Install(Path.Combine(feed, published.PackageName), expected: published);
        return published;
    }
}
