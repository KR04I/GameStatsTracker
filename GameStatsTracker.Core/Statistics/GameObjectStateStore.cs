using System.Collections.ObjectModel;

namespace GameStatsTracker.Core.Statistics;

public readonly record struct GameObjectKey(string Kind, string ObjectId);
public enum GameObjectStatus { Unknown, Available, Discovered, Completed }
public enum StatisticsAvailability { Ready, Loading, Unavailable }

public sealed record GameStateSnapshot(
    string GameId, string SessionId, string Source, DateTime ObservedAtUtc,
    StatisticsAvailability Availability, string Message,
    IReadOnlyDictionary<GameObjectKey, GameObjectStatus> Objects)
{
    public int CatalogVersion { get; init; } = 1;
    public static GameStateSnapshot Create(string gameId, string sessionId, string source,
        StatisticsAvailability availability, string message,
        IEnumerable<KeyValuePair<GameObjectKey, GameObjectStatus>> objects) =>
        new(gameId, sessionId, source, DateTime.UtcNow, availability, message,
            new ReadOnlyDictionary<GameObjectKey, GameObjectStatus>(objects.ToDictionary(p => p.Key, p => p.Value)));
}

/// <summary>Latest independent snapshot per game. No union of progress across sessions.</summary>
public sealed class GameObjectStateStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, GameStateSnapshot> _snapshots = new(StringComparer.Ordinal);
    public event Action<GameStateSnapshot>? Changed;

    public GameStateSnapshot? Get(string gameId)
    {
        lock (_gate) return _snapshots.GetValueOrDefault(gameId);
    }

    public void Publish(GameStateSnapshot snapshot)
    {
        // Take ownership of an immutable copy, including snapshots constructed by other adapters.
        var owned = snapshot with
        {
            Objects = new ReadOnlyDictionary<GameObjectKey, GameObjectStatus>(snapshot.Objects.ToDictionary(p => p.Key, p => p.Value))
        };
        lock (_gate) _snapshots[snapshot.GameId] = owned;
        Changed?.Invoke(owned);
    }
}

public sealed record GameObjectDefinition(string Kind, string ObjectId, string Title)
{
    public IReadOnlyList<GameObjectDefinition>? Members { get; init; }
}
public sealed record GameObjectCatalog(string GameId, int Version, IReadOnlyList<GameObjectDefinition> Objects);
