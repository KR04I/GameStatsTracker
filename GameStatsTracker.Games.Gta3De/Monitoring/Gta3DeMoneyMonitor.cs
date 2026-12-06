namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed class Gta3DeMoneyMonitor : IDisposable
{
    private readonly string _filePath;
    private int _firstOffset;
    private int _secondOffset;
    private readonly MoneySnapshotReader _snapshotReader;
    private readonly FileSystemWatcher _watcher;
    private readonly CancellationTokenSource _stopSource;
    private readonly SemaphoreSlim _processingLock;
    private readonly object _stateLock;

    private MoneySnapshot? _lastSnapshot;
    private bool _started;
    private bool _disposed;
    private int _changeQueued;

    public Gta3DeMoneyMonitor(
        string filePath,
        int firstOffset,
        int secondOffset,
        MoneySnapshotReader snapshotReader)
    {
        _filePath = Path.GetFullPath(filePath);
        _firstOffset = firstOffset;
        _secondOffset = secondOffset;
        _snapshotReader = snapshotReader;

        string? directory =
            Path.GetDirectoryName(_filePath);

        string fileName =
            Path.GetFileName(_filePath);

        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException(
                "Не удалось определить папку файла.");
        }

        _watcher = new FileSystemWatcher(
            directory,
            fileName)
        {
            NotifyFilter =
                NotifyFilters.LastWrite |
                NotifyFilters.Size |
                NotifyFilters.FileName,
            IncludeSubdirectories = false,
            EnableRaisingEvents = false
        };

        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _watcher.Renamed += OnFileRenamed;

        _stopSource = new CancellationTokenSource();
        _processingLock = new SemaphoreSlim(1, 1);
        _stateLock = new object();
    }

    public event EventHandler<MoneyChangedEventArgs>?
        MoneyChanged;

    public event EventHandler<string>? ReadWarning;

    public MoneySnapshot? LastSnapshot
    {
        get
        {
            lock (_stateLock)
            {
                return _lastSnapshot;
            }
        }
    }

    public async Task StartAsync()
    {
        ThrowIfDisposed();

        if (_started)
        {
            throw new InvalidOperationException(
                "Монитор уже запущен.");
        }

        MoneySnapshot initial =
            await _snapshotReader.ReadAsync(
                _filePath,
                _firstOffset,
                _secondOffset,
                _stopSource.Token);

        _firstOffset = initial.FirstOffset;
        _secondOffset = initial.SecondOffset;

        lock (_stateLock)
        {
            _lastSnapshot = initial;
            _started = true;
        }

        _watcher.EnableRaisingEvents = true;
    }

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        _watcher.EnableRaisingEvents = false;

        lock (_stateLock)
        {
            _started = false;
        }

        if (!_stopSource.IsCancellationRequested)
        {
            _stopSource.Cancel();
        }
    }

    private void OnFileChanged(
        object sender,
        FileSystemEventArgs eventArgs)
    {
        QueueFileProcessing();
    }

    private void OnFileRenamed(
        object sender,
        RenamedEventArgs eventArgs)
    {
        QueueFileProcessing();
    }

    private void QueueFileProcessing()
    {
        if (_disposed || !_started)
        {
            return;
        }

        if (Interlocked.Exchange(
                ref _changeQueued,
                1) == 0)
        {
            _ = ProcessFileChangeAsync();
        }
    }

    private async Task ProcessFileChangeAsync()
    {
        if (!await _processingLock.WaitAsync(0))
        {
            Interlocked.Exchange(
                ref _changeQueued,
                0);

            return;
        }

        try
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(1500),
                _stopSource.Token);

            MoneySnapshot? previousSnapshot;

            lock (_stateLock)
            {
                previousSnapshot = _lastSnapshot;
            }

            int? expectedValue =
                previousSnapshot?.Value;

            MoneySnapshot current =
                await _snapshotReader.ReadAsync(
                    _filePath,
                    _firstOffset,
                    _secondOffset,
                    _stopSource.Token,
                    expectedValue);

            if (previousSnapshot is null)
            {
                _firstOffset = current.FirstOffset;
                _secondOffset = current.SecondOffset;

                lock (_stateLock)
                {
                    _lastSnapshot = current;
                }

                return;
            }

            MoneySnapshot previous =
                previousSnapshot;

            bool addressChanged =
                previous.FirstOffset != current.FirstOffset ||
                previous.SecondOffset != current.SecondOffset;

            if (addressChanged)
            {
                ReadWarning?.Invoke(
                    this,
                    "Денежная пара переместилась: " +
                    $"0x{previous.FirstOffset:X8} / " +
                    $"0x{previous.SecondOffset:X8} → " +
                    $"0x{current.FirstOffset:X8} / " +
                    $"0x{current.SecondOffset:X8}.");
            }

            _firstOffset = current.FirstOffset;
            _secondOffset = current.SecondOffset;

            lock (_stateLock)
            {
                _lastSnapshot = current;
            }

            // Изменение адреса без изменения суммы
            // не является изменением денег.
            if (current.Value == previous.Value)
            {
                return;
            }

            MoneyChanged?.Invoke(
                this,
                new MoneyChangedEventArgs(
                    previous,
                    current));
        }
        catch (OperationCanceledException)
        {
            // Нормальная ситуация при остановке мониторинга.
        }
        catch (Exception exception)
        {
            ReadWarning?.Invoke(
                this,
                $"Изменение обнаружено, но файл не прочитан: " +
                $"{exception.Message}");
        }
        finally
        {
            _processingLock.Release();

            Interlocked.Exchange(
                ref _changeQueued,
                0);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(
                nameof(Gta3DeMoneyMonitor));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Stop();

        _watcher.Dispose();
        _stopSource.Dispose();
        _processingLock.Dispose();
    }
}
