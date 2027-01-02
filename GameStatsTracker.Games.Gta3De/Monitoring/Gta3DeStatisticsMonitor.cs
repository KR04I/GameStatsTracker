using System.Globalization;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Monitoring;

/// <summary>One polling owner per adapter, independent of all windows and map content.</summary>
public sealed class Gta3DeStatisticsMonitor : IDisposable
{
    private readonly GameObjectStateStore _store;
    private readonly object _lifecycle = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Gta3DeRuntimeReader _runtime = new();
    private readonly StableSaveReader _stable = new();
    private readonly Gta3DeMoneyService _money;
    private readonly Gta3DeHiddenPackageService _packages;
    private readonly Gta3DeSaveLocator _locator;
    private Task? _loop;
    private int _force = 1;
    private bool _disposed;
    private bool _resourcesReleased;
    private RuntimeReadState _runtimeState = RuntimeReadState.NotRunning;
    private string? _lastRuntimeMessage;
    private string? _lastError;
    private string? _session;
    private Gta3DeHiddenPackageSnapshot? _previous;
    private (string Path, long Length, DateTime WriteTime)? _file;
    private DateTime _nextSave;
    private Task<(string Path, long Length, DateTime WriteTime, byte[] Data)>? _pendingSave;

    public event Action<string>? Log;
    public event Action<int, Gta3DePlayer?, Gta3DeHiddenPackageSnapshot?, MissionSnapshot?>? LiveFrame;
    public event Action<Gta3DeMoneySnapshot>? MoneyChanged;
    public event Action<string>? MoneyError;
    public event Action<Gta3DeHiddenPackageSnapshot, bool>? PackagesChanged;
    public event Action<string>? PackagesUnavailable;
    public event Action<MissionSnapshot>? MissionsChanged;
    public event Action<string>? MissionsUnavailable;
    public event Action<DetailedStatisticsSnapshot>? DetailedStatisticsChanged;
    private MissionSnapshot? _missions;
    private DetailedStatisticsSnapshot? _statistics;
    private void SetStatistics(DetailedStatisticsSnapshot value)
    {
        _statistics = value;
        DetailedStatisticsChanged?.Invoke(value);
    }

    public Gta3DeStatisticsMonitor(GameObjectStateStore store, string? saveDirectory = null)
    {
        _store = store;
        var reader = new SaveFileReader();
        _money = new(reader, m => Log?.Invoke(m));
        _packages = new(reader);
        _locator = new(m => Log?.Invoke(m), saveDirectory);
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _loop ??= Task.Run(RunAsync);
        }
    }
    public void Refresh() { Interlocked.Exchange(ref _force, 1); Start(); }

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            do { await PollAsync(Interlocked.Exchange(ref _force, 0) != 0); }
            while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally
        {
            if (_pendingSave is not null)
                try { await _pendingSave; } catch (Exception) { /* Observe a cancelled/failed pending read. */ }
            _runtime.Dispose();
            lock (_lifecycle) { _resourcesReleased = true; _stop.Dispose(); }
        }
    }

    private async Task PollAsync(bool force)
    {
        try
        {
            var live = _runtime.Read();
            LiveFrame?.Invoke(_runtime.ProcessId ?? 0, _runtime.Player, live.Packages, _runtime.Missions);
            bool returnedToSave = _runtimeState != RuntimeReadState.NotRunning && live.State == RuntimeReadState.NotRunning;
            _runtimeState = live.State;
            if (_lastRuntimeMessage != live.Message) { Log?.Invoke(live.Message); _lastRuntimeMessage = live.Message; }
            if (live.State == RuntimeReadState.Ready && live.Packages is { } packages)
            {
                _missions = _runtime.Missions;
                SetStatistics(_runtime.DetailedStatistics ?? Gta3DeDetailedStatisticsReader.Empty("Ожидание согласованной live-статистики."));
                if (_missions is not null) MissionsChanged?.Invoke(_missions);
                else MissionsUnavailable?.Invoke("Ожидание согласованного live-состояния миссий.");
                Publish(packages, true, live.SessionId ?? "runtime");
            }
            else
            {
                if (live.State != RuntimeReadState.NotRunning)
                {
                    _previous = null; _session = null;
                    Unavailable(live.Message, live.State == RuntimeReadState.Loading ? StatisticsAvailability.Loading : StatisticsAvailability.Unavailable, "Память игры");
                }
            }
            if (returnedToSave)
            {
                _file = null;
                Unavailable("Игра закрыта. Чтение последнего сохранения…", StatisticsAvailability.Loading, "Сохранение");
            }
            // Stable save reads intentionally take >=500 ms. Never stall the 250 ms runtime loop.
            if (_pendingSave is { IsCompleted: true } pending)
            {
                _pendingSave = null;
                var saved = await pending;
                _stop.Token.ThrowIfCancellationRequested();
                Log?.Invoke($"Синхронизация: {saved.Path}");
                MoneyChanged?.Invoke(_money.ReadSnapshot(saved.Path, saved.Data));
                if (_runtimeState == RuntimeReadState.NotRunning)
                {
                    try { SetStatistics(Gta3DeDetailedStatisticsReader.ReadSave(saved.Data, $"Сохранение · не live · {Path.GetFileName(saved.Path)} · {saved.WriteTime.ToLocalTime():dd.MM.yyyy HH:mm:ss}")); }
                    catch (InvalidDataException ex) { SetStatistics(Gta3DeDetailedStatisticsReader.Empty(ex.Message)); }
                    try
                    {
                        _missions = Gta3DeMissionReader.ReadSave(saved.Data, "Сохранение · не live", "save:" + saved.Path);
                        MissionsChanged?.Invoke(_missions);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException)
                    {
                        _missions = null; MissionsUnavailable?.Invoke("Миссии: " + ex.Message);
                    }
                    try { Publish(_packages.Parse(saved.Data, saved.Path, saved.WriteTime), false, "save:" + saved.Path); }
                    catch (InvalidDataException ex)
                    {
                        Unavailable(ex.Message, StatisticsAvailability.Unavailable, "Сохранение");
                        if (_lastError != ex.Message) Log?.Invoke($"Ошибка пакетов: {ex.Message}");
                        _lastError = ex.Message; _file = null; return;
                    }
                }
                _file = (saved.Path, saved.Length, saved.WriteTime); _lastError = null;
            }
            if (_pendingSave is not null) return;
            if (!force && !returnedToSave && DateTime.UtcNow < _nextSave) return;
            _nextSave = DateTime.UtcNow.AddSeconds(2);
            var saves = _locator.FindAllSavesByNewest();
            if (saves.Count == 0) throw new FileNotFoundException("Сохранения GTA III DE не найдены.");
            string path = saves[0];
            var info = new FileInfo(path);
            var version = (path, info.Length, info.LastWriteTimeUtc);
            if (!force && _file == version) return;
            _pendingSave = ReadSaveAsync(path, info.Length, info.LastWriteTimeUtc);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (_lastError != ex.Message) Log?.Invoke($"Ошибка обновления: {ex.Message}");
            _lastError = ex.Message; _file = null;
            if (_runtimeState == RuntimeReadState.NotRunning)
                Unavailable(ex.Message, StatisticsAvailability.Unavailable, "Сохранение");
            MoneyError?.Invoke(ex.Message);
        }
    }

    private async Task<(string, long, DateTime, byte[])> ReadSaveAsync(string path, long length, DateTime writeTime)
    {
        var data = await _stable.ReadStableAsync(path, _stop.Token);
        return (path, length, writeTime, data);
    }

    private void Publish(Gta3DeHiddenPackageSnapshot snapshot, bool live, string session)
    {
        if (_session == session && _previous is { } previous)
        {
            foreach (var p in snapshot.Packages.Where(p => p.IsCollected != previous.Packages[p.Number - 1].IsCollected))
                Log?.Invoke($"{(live ? "Live" : "Save")}-состояние пакета #{p.Number}: {(p.IsCollected ? "собран" : "не собран")}. " +
                    "Изменение состояния (подбор либо загрузка другого состояния игры).");
        }
        else Log?.Invoke("Получена исходная статистика пакетов (не события подбора): " +
            string.Join(", ", snapshot.Packages.Where(p => p.IsCollected).Select(p => $"#{p.Number}")));
        _previous = snapshot; _session = session;
        _store.Publish(GameStateSnapshot.Create(Gta3DeObjectCatalog.GameId, session,
            live ? "Память игры · live · опрос 250 мс" : "Сохранение · не live",
            StatisticsAvailability.Ready, live ? "Статистика в реальном времени" : $"Состояние сохранения {snapshot.LastWriteTimeUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}",
            snapshot.Packages.Select(p => KeyValuePair.Create(new GameObjectKey("hidden-package", p.Number.ToString(CultureInfo.InvariantCulture)),
                 p.IsCollected ? GameObjectStatus.Completed : GameObjectStatus.Available))
                .Concat(_missions?.Missions.Select(m => KeyValuePair.Create(new GameObjectKey("mission", m.Definition.Id),
                    m.IsCompleted switch { true => GameObjectStatus.Completed, false => GameObjectStatus.Available, _ => GameObjectStatus.Unknown }))
                    ?? [])) with
        {
            Statistics = (_statistics?.Rows ?? []).Select(row => KeyValuePair.Create(row.Id, row.Value))
                .Concat(_missions?.Counters ?? []).ToDictionary(pair => pair.Key, pair => pair.Value)
        });
        PackagesChanged?.Invoke(snapshot, live);
    }

    private void Unavailable(string message, StatisticsAvailability availability, string source)
    {
        SetStatistics(Gta3DeDetailedStatisticsReader.Empty(message));
        _missions = null; MissionsUnavailable?.Invoke(message);
        _store.Publish(GameStateSnapshot.Create(Gta3DeObjectCatalog.GameId, "", source, availability, message, []));
        PackagesUnavailable?.Invoke(message);
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed) return;
            _disposed = true;
            if (_loop is null) { _runtime.Dispose(); _stop.Dispose(); }
            else if (!_resourcesReleased) _stop.Cancel();
        }
    }
}
