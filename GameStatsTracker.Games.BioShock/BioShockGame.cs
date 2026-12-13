using GameStatsTracker.Core.Statistics;

namespace GameStatsTracker.Games.BioShock;

public static class BioShockGame
{
    public const string Id = "bioshock-legacy";
    public const int SteamAppId = 409710;
    public const string ProcessName = "BioshockHD";
    // Identifies the inspected executable, NOT a verified runtime memory layout.
    public const string InspectedExecutableSha256 = "18D4543E888DFAC47413B3D78E389D3D52281CD72E98E9FD733B4364B77EE14D";

    // Individual collectible IDs must be verified against game data before inclusion.
    public static GameObjectCatalog CreateCatalog() => new(Id, 1, []);

    public static string SaveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BioshockHD", "BioShock", "SaveGames");
}
