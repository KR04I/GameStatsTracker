using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Services;

public sealed record Gta3DeMoneySnapshot(
    string FullPath,
    DateTime LastWriteTimeUtc,
    int FileSize,
    int? Money,
    string Source,
    string? Error)
{
    public bool Success => Money is not null && Error is null;
}

public sealed record Gta3DeMoneyData(int Money, int HudMoney, int MoneyOffset, int HudMoneyOffset);

/// <summary>
/// Reads the wallet from PlayerInfo+0x00 in a validated DE block chain.
/// PlayerInfo+0x0F is the animated HUD readout, not a second wallet.
/// Never guesses money from equal integers or a distance from EOF.
/// </summary>
public sealed class Gta3DeMoneyService
{
    private readonly SaveFileReader _reader;
    private readonly Action<string>? _log;

    public Gta3DeMoneyService(SaveFileReader reader, Action<string>? log = null)
    {
        _reader = reader;
        _log = log;
    }

    /// <summary>Parses a stable copy; throws on unknown/corrupt layouts.</summary>
    public Gta3DeMoneyData Parse(byte[] data)
    {
        var layout = Gta3DeSaveLayoutReader.Read(data);
        int offset = layout.PlayerInfo.DataOffset;
        int money = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        int hudMoney = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 0x0F));
        if (money < 0 || hudMoney < 0)
            throw new InvalidDataException("Некорректная отрицательная сумма денег в PlayerInfo.");

        return new Gta3DeMoneyData(money, hudMoney, offset, offset + 0x0F);
    }

    public Gta3DeMoneySnapshot ReadSnapshot(string path, byte[]? saveData = null)
    {
        string fullPath = Path.GetFullPath(path);
        try
        {
            byte[] data = saveData ?? _reader.Read(path);
            var values = Parse(data);
            string source = $"PlayerInfo +0x00 (offset {values.MoneyOffset})";
            Log($"Чтение: {fullPath} ({data.Length} байт)");
            Log($"PlayerInfo: деньги@{values.MoneyOffset}={values.Money:N0}, " +
                $"HUD@{values.HudMoneyOffset}={values.HudMoney:N0}.");
            if (values.Money != values.HudMoney)
                Log("HUD отличается от кошелька; используется кошелёк PlayerInfo +0x00.");
            Log($"Деньги: {values.Money:N0} (источник: {source})");

            return new Gta3DeMoneySnapshot(fullPath, File.GetLastWriteTimeUtc(path),
                data.Length, values.Money, source, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log($"Ошибка чтения денег: {ex.Message}");
            return new Gta3DeMoneySnapshot(fullPath,
                File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue,
                saveData?.Length ?? 0, null, "Не определено", ex.Message);
        }
    }

    private void Log(string message) => _log?.Invoke(message);
}
