namespace GameStatsTracker.Games.Gta3De.Readers;

/// <summary>
/// Pure translation of supported LibertyCity.exe RVA 0x10A4500.
/// Offsets refer to the serialized Stats payload, not contiguous runtime memory.
/// No achievement callbacks or game code are invoked.
/// </summary>
public static class Gta3DeCriminalRating
{
    public static IReadOnlyList<(int SaveOffset, int Rva)> Inputs { get; } = Array.AsReadOnly(new[]
    {
        (0x6C, 0x50396A8), (0x8C, 0x50396F8), (0x90, 0x50396FC),
        (0xF8, 0x503A51C), (0xFC, 0x503A588), (0xF4, 0x503A560),
        (0xF0, 0x503A564), (0x198, 0x504CE04), (0x80, 0x503A570),
        (0x7C, 0x50396AC), (0x70, 0x5039448), (0x74, 0x5039440),
        (0x88, 0x504CEE0), (0xC8, 0x504CE68), (0xCC, 0x503A5B0)
    });

    public static int? Calculate(Func<int, int?> stat, int? money)
    {
        if (money is null) return null;
        var values = new Dictionary<int, int>();
        foreach (var (offset, _) in Inputs)
        {
            if (stat(offset) is not { } value) return null;
            values[offset] = value;
        }
        int S(int offset) => values[offset];
        unchecked
        {
            int score = Math.Max(0, money.Value / 1000 - 3 * (S(0x8C) + S(0x90))
                + 30 * S(0x6C) + 10 * S(0xF8) + S(0xFC) + S(0xF4) + S(0xF0) + S(0x198));
            // Each SSE divss/mulss/addss rounds to float32; each cvttss2si truncates.
            if (S(0x7C) > 100) score = AddRatio(score, S(0x80), S(0x7C), 500f);
            if (S(0x74) != 0) score = AddRatio(score, S(0x70), S(0x74), 1000f);
            score += 5 * S(0x88) + S(0x80) / 100;
            if (S(0xC8) == 0) score = Math.Min(score, 3521);
            if (S(0xCC) == 0) score = Math.Min(score, 4552);
            return score;
        }
    }

    private static int AddRatio(int score, int numerator, int denominator, float multiplier)
    {
        float ratio = (float)numerator / (float)denominator;
        float bonus = ratio * multiplier;
        float sum = bonus + (float)score;
        // x64 cvttss2si returns INT_MIN for NaN or out-of-range values.
        return !float.IsFinite(sum) || sum >= 2147483648f || sum < -2147483648f
            ? int.MinValue : (int)sum;
    }
}
