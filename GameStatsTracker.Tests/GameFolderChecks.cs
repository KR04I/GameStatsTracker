using System.Buffers.Binary;
using System.Text;
using GameStatsTracker.Desktop;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.SDK;

internal static class GameFolderChecks
{
    public static void Run(string repo, Action<bool, string> check)
    {
        using var gta = new GtaModule();
        using var bio = new BioShockModule();
        var temp = Directory.CreateTempSubdirectory("gst-folders-");
        string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine(temp.FullName, Path.Combine(parts))).FullName;
        try
        {
            string client = Folder("Steam");
            string library = Folder("Вторая библиотека");
            string custom = Folder("Вторая библиотека", "steamapps", "common", "Своя папка");
            var libraryFile = Path.Combine(Folder("Steam", "steamapps"), "libraryfolders.vdf");
            File.WriteAllText(libraryFile, $"\"libraryfolders\"\n{{\n\"1\"\n{{\n  \"path\"  \"{library.Replace("\\", "\\\\")}\"\n}}\n}}");
            string manifest = Path.Combine(library, "steamapps", "appmanifest_1546970.acf");
            File.WriteAllText(manifest, "\"appid\" \"1546970\"\n\"installdir\" \"Своя папка\"");
            string[] steam = WindowsGameLocations.SteamInstallations([client], 1546970, []).ToArray();
            check(steam.SequenceEqual([custom]), "Secondary Steam library and nonstandard installation name");
            File.WriteAllText(manifest, "\"appid\" \"1546970\"\n\"installdir\" \"../wrong\"");
            check(!WindowsGameLocations.SteamInstallations([client], 1546970, []).Any(), "Ignore invalid Steam installation names");
            File.WriteAllText(libraryFile, $"\"1\" \"{library}\"");
            check(WindowsGameLocations.SteamInstallations([client], 1546970, ["Своя папка"]).Contains(custom), "Older Steam library format");

            string docs = Folder("Документы");
            string profile = Folder("Документы", gta.FolderProfile.DocumentsSubfolder, "test-user");
            var slot = Path.Combine(profile, "GTA3sf1.sav");
            File.Copy(Path.Combine(repo, "samples", "E_other_money.sav"), slot);
            string user = Folder("UserData", gta.GameId);
            var locator = new GameFolderLocator(gta.FolderProfile, 1546970, user);
            new GameFolderLocator(gta.FolderProfile, 1546970, Path.Combine(user, "first-launch")).Reset();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            bool cancelled = false;
            try { locator.Find(steam, [docs], cancellation.Token); } catch (OperationCanceledException) { cancelled = true; }
            check(cancelled, "Discovery can be cancelled before reading any game data");
            var found = locator.Find(steam, [docs], default);
            check(found.Installation is null && found.Saves == Directory.GetParent(profile)!.FullName,
                "Missing installation still finds GTA profiles in redirected Documents");
            check(new Gta3DeSaveLocator(directory: found.Saves).FindLatestSave() == slot &&
                  new Gta3DeSaveLocator(directory: profile).FindLatestSave() == slot, "GTA reads a profile root or a single profile");
            var prompt = new GameFoldersViewModel(locator, found, _ => Task.CompletedTask);
            check(prompt.Expanded && prompt.Saves == found.Saves, "Offer manual selection with the detected folder prefilled");
            static bool Rejected(GameFolderLocator locator, GameFolders selection)
            {
                try { locator.Save(selection); return false; }
                catch (InvalidDataException) { return true; }
            }
            check(Rejected(locator, new(custom, null)) && Rejected(locator, new("relative", null)) &&
                  Rejected(locator, new(null, null)) && !Directory.EnumerateFiles(user).Any(), "Invalid paths are never persisted");
            string wrong = Folder("Invalid Saves");
            File.WriteAllText(Path.Combine(wrong, "GTA3sf1.sav"), "not a save");
            File.WriteAllText(Path.Combine(wrong, "first.bsb"), "not a BioShock save");
            check(Rejected(locator, new(null, wrong)), "GTA rejects files with a matching extension but invalid content");
            string bioSaves = Folder("Профиль BioShock");
            byte[] header = new byte[BioShockSaveReader.HeaderSize];
            "RGMH"u8.CopyTo(header);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), header.Length);
            Encoding.Unicode.GetBytes("Bioshock").CopyTo(header, 40);
            Encoding.Unicode.GetBytes("1-Welcome - Test").CopyTo(header, 2088);
            File.WriteAllBytes(Path.Combine(bioSaves, "slot.bsb"), header);
            var second = new GameFolderLocator(bio.FolderProfile, 409710, Folder("UserData", bio.GameId));
            check(Rejected(second, new(null, wrong)) && Rejected(second, new(null, profile)), "BioShock rejects wrong or corrupt saves");
            second.Save(new(null, bioSaves));
            var bioshock = second.Find([], [], default);
            check(bioshock.Saves == bioSaves && BioShockSaveLocator.ReadLatestSave(bioshock.Saves)?.Metadata.LevelId == "1-Welcome",
                "BioShock reads an independently selected save folder");
            string exe = Path.Combine(custom, gta.FolderProfile.Executable);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "invalid image");
            string data = Path.Combine(custom, gta.FolderProfile.RequiredFiles.Single());
            Directory.CreateDirectory(Path.GetDirectoryName(data)!);
            File.WriteAllText(data, "fixture");
            check(Rejected(locator, new(custom, null)), "A fake executable name is insufficient");
            if (OperatingSystem.IsWindows())
            {
                File.Copy(Environment.ProcessPath!, exe, true);
                check(locator.Find(steam, [docs], default) == new GameFolders(custom, found.Saves), "Detect a complete folder layout and profile");
                check(Rejected(second, new(custom, null)), "Reject a different game's installation");
                locator.Save(new(custom, profile));
                var restored = new GameFolderLocator(gta.FolderProfile, 1546970, user);
                check(restored.Find([], [], default) == new GameFolders(custom, profile), "Restore validated choices across launches");
                check(Rejected(restored, new(wrong, profile)) && restored.Find([], [], default).Installation == custom,
                    "A bad replacement leaves the valid configuration intact");
                File.Delete(data);
                check(restored.Find([], [], default) == new GameFolders(null, profile), "Moved or incomplete installation is revalidated");
                File.WriteAllText(data, "fixture");
                var savesLocal = Directory.CreateDirectory(Path.Combine(custom, "Profiles", "profile")).FullName;
                File.Copy(slot, Path.Combine(savesLocal, "GTA3sf2.sav"));
                restored.Save(new(custom, null));
                check(restored.Find([], [], default).Saves == Path.Combine(custom, "Profiles"), "Custom game root supplies local profiles");
            }
            locator.Reset();
            check(locator.Find([], [], default) == new GameFolders(null, null) && second.Find([], [], default).Saves == bioSaves,
                "Reset is isolated by game");
            File.WriteAllText(Path.Combine(user, "game-folders.json"), "{");
            check(locator.Find([], [docs], default).Saves == found.Saves, "Broken settings fall back to automatic lookup");
        }
        finally { temp.Delete(true); }
    }
}
