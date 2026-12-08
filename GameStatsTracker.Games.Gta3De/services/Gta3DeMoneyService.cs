using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>
/// Результат чтения денег из сохранения GTA III DE.
/// </summary>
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

/// <summary>
/// Читает сумму денег из сохранения GTA III Definitive Edition.
///
/// Логика из экспериментов на образцах A–D (консольное исследование):
/// в «хвосте» файла деньги хранятся двумя одинаковыми int32-полями
/// на расстоянии 15 байт друг от друга. Основной способ — фиксированные
/// смещения от конца файла: size-2323 и size-2308. Дополнительно
/// выполняется проверка через сканер кандидатов: если фиксированные
/// смещения не дают согласованной пары, значение берётся из кандидатов.
/// </summary>
public sealed class Gta3DeMoneyService
{
    private const int FirstDistanceFromEnd = 2323;
    private const int SecondDistanceFromEnd = 2308;
    private const int CandidateDistance = 15;
    private const int TailBytesToScan = 16 * 1024;

    private readonly SaveFileReader _reader;
    private readonly Action<string>? _log;

    public Gta3DeMoneyService(SaveFileReader reader, Action<string>? log = null)
    {
        _reader = reader;
        _log = log;
    }

    public Gta3DeMoneySnapshot ReadSnapshot(string path, byte[]? saveData = null)
    {
        try
        {
            byte[] data = saveData ?? _reader.Read(path);

            Log($"Чтение: {Path.GetFullPath(path)} ({data.Length} байт)");

            int? money = TryReadFromFixedOffsets(data);
            string source = "Фиксированные смещения (size-2323 / size-2308)";

            if (money is null)
            {
                Log("Фиксированные смещения не дали согласованной пары, переход к сканеру кандидатов.");

                (money, source) = TryReadFromCandidates(data);
            }

            if (money is null)
            {
                Log("Деньги не определены: согласованная пара не найдена.");
                return new Gta3DeMoneySnapshot(
                    Path.GetFullPath(path),
                    File.GetLastWriteTimeUtc(path),
                    data.Length,
                    null,
                    "Не определено",
                    "Не удалось определить сумму денег: согласованное поле не найдено.");
            }

            Log($"Деньги: {money.Value:N0} (источник: {source})");

            return new Gta3DeMoneySnapshot(
                Path.GetFullPath(path),
                File.GetLastWriteTimeUtc(path),
                data.Length,
                money,
                source,
                null);
        }
        catch (Exception ex)
        {
            Log($"Ошибка чтения денег: {ex.Message}");
            return new Gta3DeMoneySnapshot(
                Path.GetFullPath(path),
                File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue,
                0,
                null,
                "Ошибка",
                ex.Message);
        }
    }

    /// <summary>
    /// Основной путь: два int32-поля на фиксированных смещениях от конца файла.
    /// Значение считается валидным, если оба поля равны и положительны.
    /// </summary>
    private int? TryReadFromFixedOffsets(byte[] data)
    {
        int firstOffset = data.Length - FirstDistanceFromEnd;
        int secondOffset = data.Length - SecondDistanceFromEnd;

        if (firstOffset < 0 ||
            secondOffset < 0 ||
            firstOffset > data.Length - sizeof(int) ||
            secondOffset > data.Length - sizeof(int))
        {
            Log($"Файл слишком короткий ({data.Length} байт) для фиксированных смещений.");
            return null;
        }

        int first = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
            data.AsSpan(firstOffset, sizeof(int)));

        int second = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
            data.AsSpan(secondOffset, sizeof(int)));

        Log($"Фиксированные смещения: first@{firstOffset}={first:N0}, second@{secondOffset}={second:N0}.");

        if (first <= 0 || first != second)
        {
            Log("Пара на фиксированных смещениях не согласована.");
            return null;
        }

        return first;
    }

    /// <summary>
    /// Резервный путь: сканирование хвоста файла на пары одинаковых
    /// положительных int32-полей на расстоянии 15 байт.
    /// </summary>
    private (int? Money, string Source) TryReadFromCandidates(byte[] data)
    {
        int scanStart = Math.Max(0, data.Length - TailBytesToScan);
        int lastFirstOffset = data.Length - CandidateDistance - sizeof(int);

        int bestOffset = -1;
        int bestValue = 0;
        int candidateCount = 0;

        for (int firstOffset = scanStart;
             firstOffset <= lastFirstOffset;
             firstOffset++)
        {
            int secondOffset = firstOffset + CandidateDistance;

            int first = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(firstOffset, sizeof(int)));

            int second = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
                data.AsSpan(secondOffset, sizeof(int)));

            if (first <= 0 || first != second)
            {
                continue;
            }

            candidateCount++;

            // Из нескольких кандидатов выбираем ближайший к концу файла:
            // в ходе экспериментов поле денег всегда оказывалось в хвосте.
            bestOffset = firstOffset;
            bestValue = first;
        }

        if (candidateCount == 0)
        {
            Log("Сканер кандидатов: согласованных пар не найдено.");
            return (null, "Не определено");
        }

        Log($"Сканер кандидатов: найдено пар {candidateCount}, выбрано значение {bestValue:N0} @ {bestOffset}.");

        return (bestValue, $"Сканер кандидатов (offset {bestOffset})");
    }

    private void Log(string message)
    {
        _log?.Invoke(message);
    }
}
