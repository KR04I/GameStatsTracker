using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Monitoring;

public sealed class MoneySnapshotReader
{
    private readonly StableSaveReader _stableReader;
    private readonly MoneyCandidateScanner _candidateScanner;

    public MoneySnapshotReader(
        StableSaveReader stableReader,
        MoneyCandidateScanner candidateScanner)
    {
        _stableReader = stableReader;
        _candidateScanner = candidateScanner;
    }

    public async Task<MoneySnapshot> ReadAsync(
        string path,
        int firstOffset,
        int secondOffset,
        CancellationToken cancellationToken,
        int? expectedValue = null)
    {
        byte[] data =
            await _stableReader.ReadStableAsync(
                path,
                cancellationToken);

        if (TryReadPair(
                data,
                firstOffset,
                secondOffset,
                out int value))
        {
            return CreateSnapshot(
                path,
                data,
                firstOffset,
                secondOffset,
                value);
        }

        IReadOnlyList<MoneyCandidate> candidates =
            _candidateScanner.FindCandidates(data);

        MoneyCandidate? replacement = null;

        // Если известно прежнее значение, сначала ищем
        // пару с этим значением.
        if (expectedValue.HasValue)
        {
            replacement =
                candidates.FirstOrDefault(
                    candidate =>
                        candidate.Value ==
                        expectedValue.Value);
        }

        // При первом чтении или если значение изменилось
        // используем первый найденный кандидат.
        replacement ??=
            candidates.FirstOrDefault();

        if (replacement is null)
        {
            throw new InvalidDataException(
                "Старые денежные адреса недействительны, " +
                "а новая пара кандидатов не найдена.");
        }

        return CreateSnapshot(
            path,
            data,
            replacement.FirstOffset,
            replacement.SecondOffset,
            replacement.Value);
    }

    private static bool TryReadPair(
        byte[] data,
        int firstOffset,
        int secondOffset,
        out int value)
    {
        value = 0;

        if (!IsValidOffset(firstOffset, data.Length) ||
            !IsValidOffset(secondOffset, data.Length))
        {
            return false;
        }

        int firstValue =
            BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(firstOffset, sizeof(int)));

        int secondValue =
            BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(secondOffset, sizeof(int)));

        if (firstValue <= 0)
        {
            return false;
        }

        if (firstValue != secondValue)
        {
            return false;
        }

        value = firstValue;

        return true;
    }

    private static bool IsValidOffset(
        int offset,
        int fileSize)
    {
        return offset >= 0 &&
               offset <= fileSize - sizeof(int);
    }

    private static MoneySnapshot CreateSnapshot(
        string path,
        byte[] data,
        int firstOffset,
        int secondOffset,
        int value)
    {
        return new MoneySnapshot(
            FullPath: Path.GetFullPath(path),
            FileSize: data.Length,
            FirstOffset: firstOffset,
            SecondOffset: secondOffset,
            Value: value,
            ReadAtUtc: DateTime.UtcNow);
    }
}
