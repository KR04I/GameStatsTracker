using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Runtime;

/// <summary>Call from a single background worker. Owns read-only handles; no game modifications.</summary>
public sealed class Gta3DeRuntimeReader : IDisposable
{
    public Gta3DePlayer? Player { get; private set; }
    public int? ProcessId => _process?.ProcessId;
    public MissionSnapshot? Missions { get; private set; }
    public DetailedStatisticsSnapshot? DetailedStatistics { get; private set; }
    private ReadOnlyGameProcess? _process;
    private Gta3DeRuntimeProfile? _profile;
    private DateTime _retryAfter;
    private DateTime _settleUntil;
    private int _epoch;
    private byte? _lastStart;
    private bool _wasLoading;
    private bool _disposed;
    private Gta3DeRuntimeResult _lastFailure = new(RuntimeReadState.NotRunning, "Игра не запущена.");

    public Gta3DeRuntimeResult Read()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Player = null;
        Missions = null;
        DetailedStatistics = null;
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            return new(RuntimeReadState.Unavailable, "Live-чтение GTA III DE требует Windows x64.");
        try
        {
            if (_process?.HasExited == true) Detach();
            if (_process is null)
            {
                if (DateTime.UtcNow < _retryAfter) return _lastFailure;
                _retryAfter = DateTime.UtcNow.AddSeconds(2);
                Process[] games = Process.GetProcessesByName("LibertyCity");
                if (games.Length != 1)
                {
                    foreach (var game in games) game.Dispose();
                    return _lastFailure = games.Length == 0
                        ? new(RuntimeReadState.NotRunning, "Игра не запущена; пакеты по сохранению.")
                        : new(RuntimeReadState.Unavailable, "Запущено несколько LibertyCity.exe; выберите один процесс.");
                }
                _process = new ReadOnlyGameProcess(games[0]);
                using var exe = File.OpenRead(_process.ExecutablePath);
                string hash = Convert.ToHexString(SHA256.HashData(exe));
                _profile = Gta3DeRuntimeProfile.Resolve(hash, _process.Read);
                _epoch++;
                _settleUntil = DateTime.UtcNow.AddMilliseconds(750);
            }

            var profile = _profile!;
            byte loading = _process.Read(profile.LoadingRva, 1)[0];
            byte start = _process.Read(profile.StartRva, 1)[0];
            if (loading > 1 || start > 1) throw new InvalidDataException("Неизвестное состояние загрузки игры.");
            if (loading != 0 || (_lastStart.HasValue && _lastStart != start))
            {
                if (!_wasLoading || _lastStart != start) _epoch++;
                _settleUntil = DateTime.UtcNow.AddMilliseconds(750);
            }
            _wasLoading = loading != 0;
            _lastStart = start;
            string session = $"{_process.SessionId}:{_epoch}";
            if (loading != 0 || DateTime.UtcNow < _settleUntil)
                return new(RuntimeReadState.Loading, "Игра загружается; ожидание согласованного состояния.", session);

            IReadOnlyList<HiddenPackageProgress> packages;
            try
            {
                packages = ReadConsistent(profile, _process.Read);
                try { DetailedStatistics = Gta3DeDetailedStatisticsReader.ReadRuntime(profile, _process.Read); }
                catch (InvalidDataException) { DetailedStatistics = null; }
                // Mission support must never disable the independently validated package reader.
                try
                {
                    var missions = ReadMissionsConsistent(profile, _process.Read, out var alternate);
                    Missions = new("Память игры · live", session, missions) { AlternateRampages = alternate };
                }
                catch (InvalidDataException) { Missions = null; }
            }
            catch (InvalidDataException ex)
            {
                return new(RuntimeReadState.Loading, $"Ожидание согласованного live-состояния: {ex.Message}", session);
            }
            Player = Gta3DePlayer.Read(profile, _process.BaseAddress, _process.Read, _process.ReadPedMatrix);
            return new(RuntimeReadState.Ready, "В реальном времени · память игры · опрос 250 мс", session,
                new Gta3DeHiddenPackageSnapshot($"LibertyCity.exe · PID {_process.SessionId.Split(':')[0]}",
                    DateTime.UtcNow, 0, packages.Count(p => p.IsCollected), 100, packages,
                    $"ReadProcessMemory · PICKUPS RVA 0x{profile.PickupsRva:X} · ScriptSpace +0x1094", null));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Win32Exception or
            UnauthorizedAccessException or InvalidOperationException or OverflowException)
        {
            Detach();
            _retryAfter = DateTime.UtcNow.AddSeconds(2);
            return _lastFailure = new(RuntimeReadState.Unavailable, $"Live-пакеты недоступны: {ex.Message}");
        }
    }

    /// <summary>Double-read semantic state: ignores volatile object pointers/timers in CPickup.</summary>
    public static IReadOnlyList<HiddenPackageProgress> ReadConsistent(
        Gta3DeRuntimeProfile profile, Func<int, int, byte[]> read)
    {
        byte[] flags = [read(profile.LoadingRva, 1)[0], read(profile.StartRva, 1)[0]];
        if (flags[0] != 0 || flags[1] > 1) throw new InvalidDataException("Игра загружается.");
        // Validate loaded SCM, not just plausible counters in an uninitialised menu.
        if (!read(profile.ScriptSpaceRva, 3).SequenceEqual(new byte[] { 0x02, 0x00, 0x01 }) ||
            !read(profile.ScriptSpaceRva + 0x575C, 7).SequenceEqual(new byte[] { 0xA4, 0x03, 0x4D, 0x41, 0x49, 0x4E, 0 }))
            throw new InvalidDataException("Ожидание поддерживаемого MAIN script space.");
        int counterRva = profile.ScriptSpaceRva + Gta3DeRuntimeProfile.PackageCounterOffset;
        int count = BinaryPrimitives.ReadInt32LittleEndian(read(counterRva, 4));
        var first = Gta3DeRuntimePackages.Parse(read(profile.PickupsRva, 336 * 32), count);
        var second = Gta3DeRuntimePackages.Parse(read(profile.PickupsRva, 336 * 32), count);
        int after = BinaryPrimitives.ReadInt32LittleEndian(read(counterRva, 4));
        if (count != after || !first.SequenceEqual(second) || read(profile.LoadingRva, 1)[0] != flags[0] ||
            read(profile.StartRva, 1)[0] != flags[1])
            throw new InvalidDataException("Память изменилась во время чтения; снимок не применён.");
        return second;
    }

    private void Detach()
    {
        _process?.Dispose();
        _process = null;
        _profile = null;
        _lastStart = null;
        _wasLoading = false;
    }

    public static IReadOnlyList<MissionProgress> ReadMissionsConsistent(Gta3DeRuntimeProfile profile, Func<int, int, byte[]> read) =>
        ReadMissionsConsistent(profile, read, out _);

    public static int RampageLocations(ReadOnlySpan<byte> script)
    {
        int alternate = 0;
        for (int i = 0; i < 20; i++)
            if (BinaryPrimitives.ReadInt32LittleEndian(script[(0xE10 + 4 * i)..]) == 1) alternate |= 1 << i;
        return alternate;
    }

    private static IReadOnlyList<MissionProgress> ReadMissionsConsistent(Gta3DeRuntimeProfile profile, Func<int, int, byte[]> read, out int alternate)
    {
        byte loading = read(profile.LoadingRva, 1)[0], start = read(profile.StartRva, 1)[0];
        if (loading != 0 || start > 1 ||
            !read(profile.ScriptSpaceRva + 0x575C, 7).SequenceEqual(new byte[] { 0xA4, 3, 0x4D, 0x41, 0x49, 0x4E, 0 }))
            throw new InvalidDataException("Миссии недоступны во время загрузки MAIN.");
        IReadOnlyList<MissionProgress> Capture(out int locations)
        {
            var script = read(profile.ScriptSpaceRva, Gta3DeMissionReader.RuntimeReadLength);
            locations = RampageLocations(script);
            var record = read(Gta3DeDetailedStatisticsReader.MedicBestRva, sizeof(int));
            return Gta3DeMissionReader.ParseRuntime(script, record.Length == sizeof(int) ? BinaryPrimitives.ReadInt32LittleEndian(record) : null);
        }
        var first = Capture(out alternate);
        var second = Capture(out var after);
        if (alternate != after || !first.SequenceEqual(second) || read(profile.LoadingRva, 1)[0] != loading || read(profile.StartRva, 1)[0] != start)
            throw new InvalidDataException("Миссии изменились во время чтения.");
        return second;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
    }
}
