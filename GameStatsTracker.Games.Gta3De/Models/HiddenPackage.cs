namespace GameStatsTracker.Games.Gta3De.Models;

/// <summary>
/// Спрятанный пакет в GTA III Definitive Edition.
/// </summary>
public sealed record HiddenPackage(
    int Id,
    string Title,
    string Description,
    double Latitude,
    double Longitude,
    bool IsCollected);
