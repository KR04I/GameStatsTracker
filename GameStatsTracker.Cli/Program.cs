using System.Text;
using GameStatsTracker.Core.Models;
using GameStatsTracker.Core.Services;

namespace GameStatsTracker.Cli;

internal static class Program
{
    private static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;

        var reader = new SaveFileReader();
        var inspector = new SaveInspector(reader);
        var comparer = new SaveComparer(reader);

        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("=== GameStatsTracker ===");
            Console.WriteLine("1 — Информация о файле");
            Console.WriteLine("2 — Сравнение двух файлов");
            Console.WriteLine("0 — Выход");
            Console.Write("Выбери действие: ");

            string? choice = Console.ReadLine();

            if (choice is null or "0")
            {
                return;
            }

            try
            {
                switch (choice)
                {
                    case "1":
                        InspectFile(inspector);
                        break;

                    case "2":
                        CompareFiles(comparer);
                        break;

                    default:
                        Console.WriteLine(
                            "Неизвестная команда.");
                        break;
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine();
                Console.WriteLine(
                    $"Операция не выполнена: {exception.Message}");
            }
        }
    }

    private static void InspectFile(
        SaveInspector inspector)
    {
        string path = ReadPath(
            "Введи путь к копии сохранения: ");

        SaveFileInfo info = inspector.Inspect(path);

        Console.WriteLine();
        Console.WriteLine($"Файл: {info.FullPath}");
        Console.WriteLine(
            $"Размер: {info.SizeBytes:N0} байт");
        Console.WriteLine(
            $"SHA-256: {info.Sha256}");

        Console.WriteLine();
        Console.WriteLine("Первые байты файла:");
        Console.WriteLine(info.HeaderHex);

        Console.WriteLine(
            "Файл прочитан как набор байтов.");
        Console.WriteLine(
            "Принадлежность к GTA III DE и формат пока не проверены.");
    }

    private static void CompareFiles(
        SaveComparer comparer)
    {
        string firstPath = ReadPath(
            "Путь к первому файлу: ");

        string secondPath = ReadPath(
            "Путь ко второму файлу: ");

        SaveComparisonResult result = comparer.Compare(
            firstPath,
            secondPath);

        Console.WriteLine();
        Console.WriteLine(
            $"Размер первого: {result.FirstFileSize:N0} байт");
        Console.WriteLine(
            $"Размер второго: {result.SecondFileSize:N0} байт");

        Console.WriteLine(
            $"Отличающихся байтов в общей части: " +
            $"{result.ChangedBytesInCommonPart:N0}");

        Console.WriteLine(
            $"Разница размеров: {result.ExtraBytes:N0} байт");

        Console.WriteLine(
            $"Изменённых диапазонов: " +
            $"{result.TotalChangedRanges:N0}");

        if (result.AreIdentical)
        {
            Console.WriteLine(
                "Файлы полностью совпадают.");

            return;
        }

        Console.WriteLine();
        Console.WriteLine(
            "Изменённые диапазоны в общей части:");

        foreach (ChangedRange range in result.PreviewRanges)
        {
            Console.WriteLine(
                $"0x{range.StartOffset:X8}–" +
                $"0x{range.EndOffset:X8}: " +
                $"{range.Length} байт");
        }

        if (result.TotalChangedRanges >
            result.PreviewRanges.Count)
        {
            Console.WriteLine(
                "Показаны только первые " +
                $"{result.PreviewRanges.Count} диапазонов.");
        }

        if (result.ExtraBytes > 0)
        {
            Console.WriteLine(
                "Байты за пределами более короткого файла " +
                "не входят в список диапазонов.");
        }
    }

    private static string ReadPath(string prompt)
    {
        Console.Write(prompt);

        string? input = Console.ReadLine();

        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException(
                "Путь не указан.");
        }

        // Windows может добавлять кавычки при копировании пути.
        return input.Trim().Trim('"');
    }
}
