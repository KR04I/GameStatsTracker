using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Publishing;

public static class Publisher
{
    private static byte[] Sign<T>(T value, RSA key)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value, GameProject.Json);
        return JsonSerializer.SerializeToUtf8Bytes(new SignedDocument(data, key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)), GameProject.Json);
    }
    public static GameRelease Pack(string projectFile, string output, RSA key)
    {
        if (key.KeySize < 2048) throw new InvalidDataException("Слишком короткий ключ издателя.");
        var project = GameProject.Read(projectFile);
        var root = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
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
            File.Move(temp, index, true);
            return release;
        }
        finally { File.Delete(temp); }
    }
    public static int Main(string[] args)
    {
        try
        {
            using var rsa = RSA.Create(3072);
            if (args is ["dev-key", var dir])
            {
                Directory.CreateDirectory(dir);
                string keyPath = Path.Combine(dir, "local-only.pem");
                if (!File.Exists(keyPath)) File.WriteAllText(keyPath, rsa.ExportPkcs8PrivateKeyPem());
                else rsa.ImportFromPem(File.ReadAllText(keyPath));
                File.WriteAllText(Path.Combine(dir, "publisher.pem"), rsa.ExportSubjectPublicKeyInfoPem());
            }
            else if (args is ["pack", var path, var output, var key])
            {
                rsa.ImportFromPem(File.ReadAllText(key));
                if (rsa.KeySize < 2048) throw new InvalidDataException("RSA key too small");
                Console.WriteLine(Pack(path, output, rsa).PackageName);
            }
            else throw new ArgumentException("pack <file.gstproj> <feed folder> <key.pem> | dev-key <local folder>");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
