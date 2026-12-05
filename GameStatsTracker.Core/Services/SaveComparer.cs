using GameStatsTracker.Core.Models;

namespace GameStatsTracker.Core.Services;

public sealed class SaveComparer
{
    private const int MaxPreviewRanges = 100;

    private readonly SaveFileReader _reader;

    public SaveComparer(SaveFileReader reader)
    {
        _reader = reader;
    }

    public SaveComparisonResult Compare(
        string firstPath,
        string secondPath)
    {
        byte[] first = _reader.Read(firstPath);
        byte[] second = _reader.Read(secondPath);

        int commonLength = Math.Min(
            first.Length,
            second.Length);

        long changedBytes = 0;
        int totalRanges = 0;

        var previewRanges = new List<ChangedRange>();

        int position = 0;

        while (position < commonLength)
        {
            if (first[position] == second[position])
            {
                position++;
                continue;
            }

            int start = position;

            while (position < commonLength &&
                   first[position] != second[position])
            {
                changedBytes++;
                position++;
            }

            int end = position - 1;

            totalRanges++;

            if (previewRanges.Count < MaxPreviewRanges)
            {
                previewRanges.Add(
                    new ChangedRange(start, end));
            }
        }

        long extraBytes = Math.Abs(
            (long)first.Length - second.Length);

        return new SaveComparisonResult(
            FirstFileSize: first.Length,
            SecondFileSize: second.Length,
            ChangedBytesInCommonPart: changedBytes,
            ExtraBytes: extraBytes,
            TotalChangedRanges: totalRanges,
            PreviewRanges: previewRanges.AsReadOnly());
    }
}
