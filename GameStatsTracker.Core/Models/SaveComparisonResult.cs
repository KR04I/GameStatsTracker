namespace GameStatsTracker.Core.Models;

public sealed record ChangedRange(
    int StartOffset,
    int EndOffset)
{
    public int Length => EndOffset - StartOffset + 1;
}

public sealed record SaveComparisonResult(
    int FirstFileSize,
    int SecondFileSize,
    long ChangedBytesInCommonPart,
    long ExtraBytes,
    int TotalChangedRanges,
    IReadOnlyList<ChangedRange> PreviewRanges)
{
    public bool AreIdentical =>
        ChangedBytesInCommonPart == 0 &&
        ExtraBytes == 0;
}
