namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed class StableSaveReader
{
    private readonly TimeSpan _sampleDelay;
    private readonly int _maxAttempts;

    public StableSaveReader(
        TimeSpan? sampleDelay = null,
        int maxAttempts = 12)
    {
        _sampleDelay =
            sampleDelay ?? TimeSpan.FromMilliseconds(500);

        _maxAttempts = maxAttempts;
    }

    public async Task<byte[]> ReadStableAsync(
        string path,
        CancellationToken cancellationToken)
    {
        Exception? lastException = null;

        for (int attempt = 1;
             attempt <= _maxAttempts;
             attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                byte[] first =
                    await ReadBytesAsync(
                        path,
                        cancellationToken);

                await Task.Delay(
                    _sampleDelay,
                    cancellationToken);

                byte[] second =
                    await ReadBytesAsync(
                        path,
                        cancellationToken);

                if (first.AsSpan().SequenceEqual(second))
                {
                    return second;
                }
            }
            catch (Exception exception)
                when (exception is IOException ||
                       exception is UnauthorizedAccessException ||
                       exception is InvalidDataException)
            {
                lastException = exception;
            }

            await Task.Delay(
                _sampleDelay,
                cancellationToken);
        }

        throw new IOException(
            "Файл не стабилизировался после записи.",
            lastException);
    }

    private static async Task<byte[]> ReadBytesAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "Файл сохранения не найден.",
                path);
        }

        var fileInfo = new FileInfo(path);

        if (fileInfo.Length == 0)
        {
            throw new InvalidDataException(
                "Файл пуст.");
        }

        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            options: FileOptions.Asynchronous);

        using var memoryStream = new MemoryStream();

        await stream.CopyToAsync(
            memoryStream,
            cancellationToken);

        return memoryStream.ToArray();
    }
}
