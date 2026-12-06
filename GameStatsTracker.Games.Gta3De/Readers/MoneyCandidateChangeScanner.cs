using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Readers;

public sealed class MoneyCandidateChangeScanner
{
    private const int CandidateDistance = 15;
    private const int TailBytesToScan = 16 * 1024;

    private readonly SaveFileReader _reader;

    public MoneyCandidateChangeScanner(
        SaveFileReader reader)
    {
        _reader = reader;
    }

    public IReadOnlyList<MoneyCandidateChange> FindChanges(
        string beforePath,
        string afterPath)
    {
        byte[] before = _reader.Read(beforePath);
        byte[] after = _reader.Read(afterPath);

        int scanStart = Math.Max(
            0,
            Math.Min(before.Length, after.Length)
            - TailBytesToScan);

        int lastOffset =
            Math.Min(before.Length, after.Length)
            - CandidateDistance
            - sizeof(int);

        var changes = new List<MoneyCandidateChange>();

        for (int firstOffset = scanStart;
             firstOffset <= lastOffset;
             firstOffset++)
        {
            int secondOffset =
                firstOffset + CandidateDistance;

            int beforeFirst =
                ReadInt32(before, firstOffset);

            int beforeSecond =
                ReadInt32(before, secondOffset);

            int afterFirst =
                ReadInt32(after, firstOffset);

            int afterSecond =
                ReadInt32(after, secondOffset);

            // В каждом файле оба поля должны быть равны.
            if (beforeFirst <= 0 ||
                afterFirst <= 0)
            {
                continue;
            }

            if (beforeFirst != beforeSecond)
            {
                continue;
            }

            if (afterFirst != afterSecond)
            {
                continue;
            }

            // Нас интересуют только изменившиеся пары.
            if (beforeFirst == afterFirst)
            {
                continue;
            }

            changes.Add(
                new MoneyCandidateChange(
                    FirstOffset: firstOffset,
                    SecondOffset: secondOffset,
                    FirstValue: beforeFirst,
                    SecondValue: afterFirst));
        }

        return changes.AsReadOnly();
    }

    private static int ReadInt32(
        byte[] data,
        int offset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(
            data.AsSpan(offset, sizeof(int)));
    }
}
