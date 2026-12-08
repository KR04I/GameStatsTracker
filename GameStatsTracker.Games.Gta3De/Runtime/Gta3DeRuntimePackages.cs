using System.Buffers.Binary;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Services;

namespace GameStatsTracker.Games.Gta3De.Runtime;

public enum RuntimeReadState { NotRunning, Ready, Loading, Unavailable }

public sealed record Gta3DeRuntimeResult(
    RuntimeReadState State, string Message, string? SessionId = null,
    Gta3DeHiddenPackageSnapshot? Packages = null);

/// <summary>Runtime CPickup, NOT the 28-byte serialized record.</summary>
public static class Gta3DeRuntimePackages
{
    public const int RecordSize = 32;
    public const int RecordCount = 336;

    public static IReadOnlyList<HiddenPackageProgress> Parse(byte[] records, int collected)
    {
        if (records.Length != RecordCount * RecordSize)
            throw new InvalidDataException("Некорректный размер runtime PICKUPS.");

        var positions = new HashSet<(float X, float Y, float Z)>();
        for (int i = 0; i < RecordCount; i++)
        {
            var record = records.AsSpan(i * RecordSize, RecordSize);
            if (record[0] != 5) continue;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[16..]) != 1321)
                throw new InvalidDataException("Неизвестная модель runtime-пакета.");
            float x = BinaryPrimitives.ReadSingleLittleEndian(record[20..]);
            float y = BinaryPrimitives.ReadSingleLittleEndian(record[24..]);
            float z = BinaryPrimitives.ReadSingleLittleEndian(record[28..]);
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || !positions.Add((x, y, z)))
                throw new InvalidDataException("Повреждённые/повторные координаты runtime-пакетов.");
        }
        return Gta3DeHiddenPackageService.BuildProgress(collected, positions);
    }
}
