using System.Buffers.Binary;

namespace GameStatsTracker.Core.Services;

public sealed class IntegerSearchService
{
    private readonly SaveFileReader _reader;

    public IntegerSearchService(SaveFileReader reader)
    {
        _reader = reader;
    }

    public IReadOnlyList<int> FindInt32LittleEndian(
        string path,
        int value)
    {
        byte[] data = _reader.Read(path);

        var offsets = new List<int>();

        for (int offset = 0;
             offset <= data.Length - sizeof(int);
             offset++)
        {
            int currentValue =
                BinaryPrimitives.ReadInt32LittleEndian(
                    data.AsSpan(offset, sizeof(int)));

            if (currentValue == value)
            {
                offsets.Add(offset);
            }
        }

        return offsets.AsReadOnly();
    }
}
