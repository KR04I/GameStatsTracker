using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Readers;

public sealed class MoneyCandidateScanner
{
    private const int CandidateDistance = 15;
    private const int TailBytesToScan = 16 * 1024;

    private readonly SaveFileReader _reader;

    public MoneyCandidateScanner(SaveFileReader reader)
    {
        _reader = reader;
    }

    public IReadOnlyList<MoneyCandidate> FindCandidates(
        string path)
    {
        byte[] data = _reader.Read(path);

        return FindCandidates(data);
    }

    public IReadOnlyList<MoneyCandidate> FindCandidates(
        byte[] data)
    {
        int scanStart = Math.Max(
            0,
            data.Length - TailBytesToScan);

        var candidates = new List<MoneyCandidate>();

        int lastFirstOffset =
            data.Length -
            CandidateDistance -
            sizeof(int);

        for (int firstOffset = scanStart;
             firstOffset <= lastFirstOffset;
             firstOffset++)
        {
            int secondOffset =
                firstOffset + CandidateDistance;

            int firstValue =
                BinaryPrimitives.ReadInt32LittleEndian(
                    data.AsSpan(
                        firstOffset,
                        sizeof(int)));

            int secondValue =
                BinaryPrimitives.ReadInt32LittleEndian(
                    data.AsSpan(
                        secondOffset,
                        sizeof(int)));

            // Нули и отрицательные служебные значения исключаем.
            if (firstValue <= 0)
            {
                continue;
            }

            if (firstValue != secondValue)
            {
                continue;
            }

            candidates.Add(
                new MoneyCandidate(
                    Value: firstValue,
                    FirstOffset: firstOffset,
                    SecondOffset: secondOffset));
        }

        return candidates.AsReadOnly();
    }
}
