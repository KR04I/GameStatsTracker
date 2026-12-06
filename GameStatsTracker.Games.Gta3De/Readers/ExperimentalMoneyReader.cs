using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Readers;

public sealed class ExperimentalMoneyReader
{
    // Получено экспериментально на образцах A, B, C и D.
    // Это не документированное правило формата GTA III DE.
    private const int FirstDistanceFromEnd = 2323;
    private const int SecondDistanceFromEnd = 2308;

    private readonly SaveFileReader _reader;

    public ExperimentalMoneyReader(SaveFileReader reader)
    {
        _reader = reader;
    }

    public ExperimentalMoneyResult Read(string path)
    {
        byte[] data = _reader.Read(path);

        int firstOffset = GetOffset(
            data.Length,
            FirstDistanceFromEnd);

        int secondOffset = GetOffset(
            data.Length,
            SecondDistanceFromEnd);

        int firstValue =
            BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(firstOffset, sizeof(int)));

        int secondValue =
            BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(secondOffset, sizeof(int)));

        return new ExperimentalMoneyResult(
            FullPath: Path.GetFullPath(path),
            FileSize: data.Length,
            FirstOffset: firstOffset,
            FirstValue: firstValue,
            SecondOffset: secondOffset,
            SecondValue: secondValue);
    }

    private static int GetOffset(
        int fileSize,
        int distanceFromEnd)
    {
        int offset = fileSize - distanceFromEnd;

        if (offset < 0 ||
            offset > fileSize - sizeof(int))
        {
            throw new InvalidDataException(
                "Файл слишком короткий для экспериментального чтения.");
        }

        return offset;
    }
}
