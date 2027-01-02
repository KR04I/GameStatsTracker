using System.Buffers.Binary;
using System.ComponentModel;
using System.Numerics;

namespace GameStatsTracker.Games.Gta3De.Runtime;

/// <summary>World units shared with PICKUPS. Heading is the character's forward axis, not the camera.</summary>
public readonly record struct Gta3DePlayer(Vector3 Position, Vector2 Forward)
{
    // Only called after the 1.113 executable profile has been verified. The active player slot
    // begins 0xF8 bytes before its wallet. Read only the first 0x48 bytes of the pointed-to ped.
    internal const int MatrixSize = 0x48;
    public static Gta3DePlayer? Read(Gta3DeRuntimeProfile profile, long imageBase,
        Func<int, int, byte[]> read, Func<long, byte[]> readPed)
    {
        try
        {
            const int indexRva = 0x4FC306F;
            int index = read(indexRva, 1)[0];
            if (index > 1 || read(profile.LoadingRva, 1)[0] != 0) return null;
            int slot = 0x516E060 + index * 0x178;
            long Pointer() => BinaryPrimitives.ReadInt64LittleEndian(read(slot, 8));
            long ped = Pointer();
            if (ped < 0x10000 || ped > 0x7FFF_FFFF_FFFF - MatrixSize || (ped & 7) != 0) return null;
            var data = readPed(ped);
            if (data.Length != MatrixSize || BinaryPrimitives.ReadInt64LittleEndian(data) != imageBase + 0x4075C58 ||
                Pointer() != ped || read(indexRva, 1)[0] != index || read(profile.LoadingRva, 1)[0] != 0) return null;
            float Field(int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));
            var pos = new Vector3(Field(0x38), Field(0x3C), Field(0x40));
            var forward = new Vector2(Field(0x18), Field(0x1C));
            if (!(Math.Abs(pos.X) < 4000 && Math.Abs(pos.Y) < 4000 && pos.Z is > -300 and < 2000) ||
                pos == Vector3.Zero || forward.LengthSquared() is not (>= 0.5f and <= 1.05f)) return null;
            return new(pos, Vector2.Normalize(forward));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidDataException or IOException or OverflowException)
        {
            // A disappearing ped should never interrupt progress tracking.
            return null;
        }
    }
}
