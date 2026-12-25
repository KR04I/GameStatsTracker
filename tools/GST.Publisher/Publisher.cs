using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using GameStatsTracker.Packages;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Publishing;

public static class Publisher
{
    private static byte[] Sign<T>(T value, RSA key)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value, GameProject.Json);
        return JsonSerializer.SerializeToUtf8Bytes(new SignedDocument(data, key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)), GameProject.Json);
    }

    public static DesktopRelease SignDesktop(string folder, PackageChannel channel, string version, RSA key, int revision = 0)
    {
        if (key.KeySize < 2048) throw new InvalidDataException("Слишком короткий ключ издателя.");
        DesktopRelease.ValidateVersion(channel, version);
        string path = Path.Combine(folder, DesktopRelease.FileName(version));
        DesktopRelease release = new(channel.ToString(), version, new FileInfo(path).Length, PackageManifest.Hash(path)) { Revision = revision };
        release.Validate(channel);
        File.WriteAllBytes(Path.Combine(folder, DesktopRelease.ManifestName), Sign(release, key));
        return release;
    }

    public static DesktopRelease VerifyDesktop(string folder, PackageChannel channel, string version, string publicKey)
    {
        var bytes = File.ReadAllBytes(Path.Combine(folder, "feed", DesktopRelease.ManifestName));
        var release = SignedDocument.Verify<DesktopRelease>(bytes, publicKey);
        release.Validate(channel);
        if (release.Version != version) throw new InvalidDataException("Версия установщика не совпадает с выпуском.");
        var path = Path.Combine(folder, "assets", release.InstallerName);
        if (new FileInfo(path).Length != release.Size || PackageManifest.Hash(path) != release.Sha256)
            throw new InvalidDataException("Установщик не соответствует подписанному desktop.json.");
        return release;
    }

    private static void VerifyRelease(string folder, PackageChannel channel, string version, int revision, string publicKey)
    {
        var desktop = VerifyDesktop(folder, channel, version, publicKey);
        if (desktop.Revision != revision) throw new InvalidDataException("Неверный номер сборки установщика.");
        string feed = Path.Combine(folder, "feed");
        var catalog = SignedDocument.Verify<DistributionCatalog>(File.ReadAllBytes(Path.Combine(feed, "catalog.json")), publicKey);
        catalog.Validate();
        var expected = new HashSet<string>(StringComparer.Ordinal) { "catalog.json", DesktopRelease.ManifestName };
        foreach (var game in catalog.Games)
        {
            string package = Path.Combine(feed, game.PackageName);
            if (new FileInfo(package).Length != game.Size || PackageManifest.Hash(package) != game.Sha256)
                throw new InvalidDataException("Проверьте пакет: " + game.PackageName);
            expected.Add(game.PackageName);
            if (game.CoverHash is null) continue;
            if (PackageManifest.Hash(Path.Combine(feed, game.CoverName)) != game.CoverHash)
                throw new InvalidDataException("Проверьте обложку: " + game.CoverName);
            expected.Add(game.CoverName);
        }
        if (File.Exists(Path.Combine(feed, desktop.InstallerName)))
        {
            if (PackageManifest.Hash(Path.Combine(feed, desktop.InstallerName)) != desktop.Sha256)
                throw new InvalidDataException("Копия установщика повреждена.");
            expected.Add(desktop.InstallerName);
        }
        if (!expected.SetEquals(Directory.EnumerateFileSystemEntries(feed).Select(p => Path.GetFileName(p))) ||
            Directory.EnumerateFileSystemEntries(Path.Combine(folder, "assets")).Count() != 1)
            throw new InvalidDataException("Лишние файлы в комплекте выпуска.");
    }

    public static GameRelease Pack(string projectFile, string output, RSA key)
        => Pack(projectFile, output, key, GameProject.Read(projectFile));

    internal static GameRelease Pack(string projectFile, string output, RSA key, GameProject project, Action? beforeIndex = null)
    {
        if (key.KeySize < 2048) throw new InvalidDataException("Слишком короткий ключ издателя.");
        var root = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
        if (Directory.Exists(Path.Combine(root, "BundledMaps", "BundledMaps")))
            throw new InvalidDataException("Вложенная папка BundledMaps/BundledMaps. Оставьте актуальные карты в одной папке BundledMaps.");
        if (project.Runtime is not null && !Directory.Exists(Path.Combine(root, "runtime")))
            return PackBuiltModule(root, output, key, project, beforeIndex);
        var files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
            .Select(f => Path.GetRelativePath(root, f).Replace('\\','/')).Where(PackageManifest.Allowed).Order()
            .ToDictionary(path => path, path => PackageManifest.Hash(Path.Combine(root, path)));
        var manifest = new PackageManifest(project, files);
        manifest.Validate(root);
        var release = new GameRelease(project.GameId, project.Title, project.Edition, project.Version, 0, "", files.GetValueOrDefault("cover.jpg"));
        Directory.CreateDirectory(output);
        string index = Path.Combine(output, "catalog.json");
        var catalog = File.Exists(index) ? SignedDocument.Verify<DistributionCatalog>(File.ReadAllBytes(index), key.ExportSubjectPublicKeyInfoPem()) : new(1, []);
        var archive = Path.Combine(output, release.PackageName);
        string temp = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var header = Sign(manifest, key);
            if (header.Length > PackageManifest.HeaderLimit || files.Keys.Sum(name => new FileInfo(Path.Combine(root, name)).Length) > PackageManifest.MaxBytes - header.Length)
                throw new InvalidDataException("Превышен допустимый размер пакета.");
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                using (var stream = zip.CreateEntry(PackageManifest.Name).Open()) stream.Write(header);
                foreach (var name in files.Keys) zip.CreateEntryFromFile(Path.Combine(root, name), name, CompressionLevel.Fastest);
            }
            release = release with { Size = new FileInfo(temp).Length, Sha256 = PackageManifest.Hash(temp) };
            var next = new DistributionCatalog(1, [..catalog.Games.Where(g => g.GameId != release.GameId), release]);
            next.Validate();
            var signedIndex = Sign(next, key);
            if (signedIndex.Length > DistributionCatalog.MaxBytes) throw new InvalidDataException("Каталог слишком большой.");
            File.Move(temp, archive, true);
            if (release.CoverHash is not null) File.Copy(Path.Combine(root, "cover.jpg"), Path.Combine(output, release.CoverName), true);
            File.WriteAllBytes(temp, signedIndex);
            beforeIndex?.Invoke();
            File.Move(temp, index, true);
            return release;
        }
        finally { File.Delete(temp); }
    }

    // For a source project, use only the two private DLLs produced by the regular Release build.
    // A project containing its own runtime/ is packaged directly instead. Never execute build scripts from a project.
    private static GameRelease PackBuiltModule(string root, string output, RSA key, GameProject project, Action? beforeIndex)
    {
        var module = Directory.GetParent(root) ?? throw new InvalidDataException("Не найдена папка модуля.");
        var bin = Path.Combine(module.FullName, "bin", "Release", "net10.0");
        string entry = "GST." + module.Name + ".dll";
        if (project.Runtime!.Assembly != entry || !File.Exists(Path.Combine(bin, entry)))
            throw new InvalidDataException("Нет готового runtime/. Сначала соберите модуль в Release: " + project.Runtime.Assembly);
        var stage = Directory.CreateTempSubdirectory("gst-module-");
        try
        {
            void Copy(string source, string name)
            {
                if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Недопустимая ссылка: " + name);
                string destination = Path.Combine(stage.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination);
            }
            foreach (var name in new[] { "achievements.json", "cover.jpg" })
                if (File.Exists(Path.Combine(root, name))) Copy(Path.Combine(root, name), name);
            foreach (var folder in new[] { "BundledMaps", "images" })
            {
                string path = Path.Combine(root, folder);
                if (!Directory.Exists(path)) continue;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Недопустимая ссылка: " + folder);
                foreach (string file in Directory.EnumerateFiles(path)) Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            }
            foreach (var dll in new[] { entry, "GameStatsTracker.Games." + module.Name + ".dll" })
                Copy(Path.Combine(bin, dll), Path.Combine("runtime", dll));
            return Pack(Path.Combine(stage.FullName, "game.gstproj"), output, key, project, beforeIndex);
        }
        finally { stage.Delete(true); }
    }
    private static ReleaseEntry[] SelectModules(string channel, string[] requested)
    {
        var target = channel.ToLowerInvariant() switch
        {
            "release" or "stable" => PackageChannel.Stable,
            "closedbeta" => PackageChannel.ClosedBeta,
            "development" => PackageChannel.Development,
            _ => throw new ArgumentException("Unknown feed channel.")
        };
        var entries = ReleaseEntry.Load().Where(e => e.AvailableIn(target)).ToArray();
        if (requested.Length == 0) return entries;
        var names = requested.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = entries.Where(e => names.Contains(e.Module)).ToArray();
        if (selected.Length != names.Count)
            throw new ArgumentException("Игра неизвестна или недоступна в этом канале. Для локальной проверки используйте -Development.");
        return selected;
    }

    private static void BuildFeed(string channel, string output, string[] requested, RSA key)
    {
        var entries = SelectModules(channel, requested);
        // Incremental publication is for local previews only: an old release folder could leak withdrawn packages.
        if (!channel.Equals("development", StringComparison.OrdinalIgnoreCase) && Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Для выпуска выберите новую пустую папку: " + output);
        Directory.CreateDirectory(output);
        if (entries.Length == 0)
            File.WriteAllBytes(Path.Combine(output, "catalog.json"), Sign(new DistributionCatalog(1, []), key));
        foreach (var entry in entries)
        {
            var file = Path.Combine("Modules", entry.Module, "Project", "game.gstproj");
            var project = GameProject.Read(file);
            if (project.GameId != entry.GameId)
                throw new InvalidDataException("ID игры не совпадает с Modules/releases.json: " + entry.Module);
            var release = project.Runtime is null ? Pack(file, output, key, project) :
                PackBuiltModule(Path.GetDirectoryName(Path.GetFullPath(file))!, output, key, project, null);
            Console.WriteLine(release.PackageName);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            using var rsa = RSA.Create(3072);
            if (args is ["new-key", var destinationKey])
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationKey))!);
                using var file = new FileStream(destinationKey, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(file);
                writer.Write(rsa.ExportPkcs8PrivateKeyPem());
            }
            else if (args is ["sign-desktop", var desktopChannel, var version, var folder, var publisherKey, .. var options] && options.Length <= 1)
            {
                rsa.ImportFromPem(File.ReadAllText(publisherKey));
                Console.WriteLine(SignDesktop(folder, Enum.Parse<PackageChannel>(desktopChannel), version, rsa,
                    options.Length == 0 ? 0 : int.Parse(options[0])).InstallerName);
            }
            else if (args is ["verify-release", var modeName, var expectedVersion, var expectedRevision, var root, var publicPath])
            {
                VerifyRelease(root, Enum.Parse<PackageChannel>(modeName), expectedVersion, int.Parse(expectedRevision), File.ReadAllText(publicPath));
                Console.WriteLine("Verified installer, signed manifests, packages and covers.");
            }
            else if (args is ["dev-key", var dir])
            {
                Directory.CreateDirectory(dir);
                string keyPath = Path.Combine(dir, "local-only.pem");
                if (!File.Exists(keyPath)) File.WriteAllText(keyPath, rsa.ExportPkcs8PrivateKeyPem());
                else rsa.ImportFromPem(File.ReadAllText(keyPath));
                File.WriteAllText(Path.Combine(dir, "publisher.pem"), rsa.ExportSubjectPublicKeyInfoPem());
            }
            else if (args is ["modules", var mode, .. var names])
            {
                foreach (var entry in SelectModules(mode, names)) Console.WriteLine(entry.Module);
            }
            else if (args is ["build-feed", var channel, var destination, var privateKey, .. var selected])
            {
                rsa.ImportFromPem(File.ReadAllText(privateKey));
                if (rsa.KeySize < 2048) throw new InvalidDataException("RSA key too small");
                BuildFeed(channel, destination, selected, rsa);
            }
            else if (args is ["public-key", var sourceKey])
            {
                rsa.ImportFromPem(File.ReadAllText(sourceKey));
                Console.WriteLine(rsa.ExportSubjectPublicKeyInfoPem());
            }
            else if (args is ["pack", var path, var output, var key])
            {
                rsa.ImportFromPem(File.ReadAllText(key));
                if (rsa.KeySize < 2048) throw new InvalidDataException("RSA key too small");
                var project = GameProject.Read(path);
                if (ReleaseEntry.Load().Any(e => e.GameId == project.GameId && !e.AvailableIn(PackageChannel.Stable)))
                    throw new InvalidOperationException("Игра не выпущена. Используйте Build-Feed.ps1 -Channel ClosedBeta или -Development.");
                Console.WriteLine(Pack(path, output, rsa, project).PackageName);
            }
            else if (args is ["publish-local", var source, var artifacts])
            {
                var result = TrackerDelivery.RunLocal(source, artifacts, publish: true, installRelease: true);
                Console.WriteLine("Опубликовано и установлено: " + result.PackageName);
            }
            else throw new ArgumentException("pack <file.gstproj> <feed folder> <key.pem> | dev-key <local folder> | new-key <private.pem> | sign-desktop <channel> <version> <folder> <private.pem> [revision] | verify-release <channel> <version> <revision> <folder> <public.pem> | publish-local <file.gstproj> <artifacts> | modules <channel> [modules] | build-feed <channel> <folder> <key.pem> [modules] | public-key <key.pem>");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
