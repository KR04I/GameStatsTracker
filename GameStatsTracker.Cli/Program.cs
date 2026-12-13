using System.Text;
using GameStatsTracker.Core.Models;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Monitoring;
using GameStatsTracker.Games.Gta3De.Runtime;
using System.Threading.Tasks;

namespace GameStatsTracker.Cli;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;
        if (args.FirstOrDefault() == "--diagnose-jumps")
        {
            JumpDiagnostics.Run();
            return;
        }

        if (args.FirstOrDefault() is "--live-packages" or "--live-packages-once")
        {
            await ReadLivePackagesAsync(args[0] == "--live-packages-once");
            return;
        }

        var reader = new SaveFileReader();
        var inspector = new SaveInspector(reader);
        var comparer = new SaveComparer(reader);
        var integerSearch = new IntegerSearchService(reader);
        var moneyReader = new ExperimentalMoneyReader(reader);
        var moneyScanner = new MoneyCandidateScanner(reader);
        var moneyChangeScanner = new MoneyCandidateChangeScanner(reader);
        var gta3ComparisonService = new Gta3DeComparisonService(reader);
        var saveFileLocator = new SaveFileLocator();



        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("=== GameStatsTracker ===");
            Console.WriteLine("1 — Информация о файле");
            Console.WriteLine("2 — Сравнение двух файлов");
            Console.WriteLine("3 — Найти целое число в файле");
            Console.WriteLine("4 — GTA III DE: экспериментальные денежные поля");
            Console.WriteLine("5 — GTA III DE: найти пары денежных кандидатов");
            Console.WriteLine("6 — GTA III DE: сравнить денежные кандидаты");
            Console.WriteLine("7 — GTA III DE: полный отчёт сравнения");
            Console.WriteLine("8 — GTA III DE: мониторинг денег");
            Console.WriteLine("9 — GTA III DE: спрятанные пакеты (ID и координаты)");
            Console.WriteLine("10 — GTA III DE: пакеты из памяти игры (без модов)");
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

                    case "3":
                        SearchInteger(integerSearch);
                        break;

                    case "4":
                        ReadExperimentalMoney(moneyReader);
                        break;

                    case "5":
                        ScanMoneyCandidates(moneyScanner);
                        break;

                    case "6":
                        CompareMoneyCandidates(moneyChangeScanner);
                        break;

                    case "7":
                        CreateGta3ComparisonReport(gta3ComparisonService);
                        break;

                    case "8":
                        await RunMoneyMonitorAsync(saveFileLocator);
                        break;

                    case "9":
                        ReadHiddenPackages(new Gta3DeHiddenPackageService(reader));
                        break;

                    case "10":
                        await ReadLivePackagesAsync(false);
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

    private static void ReadHiddenPackages(Gta3DeHiddenPackageService service)
    {
        string path = ReadPath("Путь к сохранению GTA III DE: ");
        var snapshot = service.ReadSnapshot(path);
        if (!snapshot.Success)
        {
            Console.WriteLine(snapshot.Error);
            return;
        }
        Console.WriteLine($"Спрятанные пакеты: {snapshot.CollectedCount}/{snapshot.TotalCount}");
        Console.WriteLine(snapshot.Source);
        Console.WriteLine("Номер = порядок создания в скрипте, не индекс PICKUPS.");
        foreach (var p in snapshot.Packages)
            Console.WriteLine($"#{p.Number:D3}: {(p.IsCollected ? "собран" : "не собран"),-10} X={p.X} Y={p.Y} Z={p.Z}");
    }

    private static async Task ReadLivePackagesAsync(bool once)
    {
        using var reader = new Gta3DeRuntimeReader();
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        string? previous = null;
        try
        {
            for (int attempt = 0; !stop.IsCancellationRequested; attempt++)
            {
                var result = await Task.Run(reader.Read);
                string text = $"{result.State}: {result.Message}";
                if (result.Packages is { } packages)
                    text += $" · {packages.CollectedCount}/100 · собраны: " +
                        string.Join(", ", packages.Packages.Where(p => p.IsCollected).Select(p => $"#{p.Number}"));
                if (text != previous) Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
                previous = text;
                if (once && (result.State != RuntimeReadState.Loading || attempt >= 12))
                {
                    Environment.ExitCode = result.State == RuntimeReadState.Ready ? 0 : 1;
                    return;
                }
                await Task.Delay(250, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static void CompareMoneyCandidates(
    MoneyCandidateChangeScanner scanner)
    {
        Console.WriteLine();
        Console.WriteLine(
            "Сравнение одинаковых пар между двумя сохранениями.");
        Console.WriteLine(
            "Показываются только изменившиеся положительные пары.");

        string beforePath = ReadPath(
            "Путь к сохранению ДО изменения: ");

        string afterPath = ReadPath(
            "Путь к сохранению ПОСЛЕ изменения: ");

        IReadOnlyList<MoneyCandidateChange> changes =
            scanner.FindChanges(
                beforePath,
                afterPath);

        Console.WriteLine();
        Console.WriteLine(
            $"Изменившихся кандидатов: {changes.Count}");

        if (changes.Count == 0)
        {
            Console.WriteLine(
                "Подходящие изменившиеся пары не найдены.");

            return;
        }

        const int maxDisplayed = 100;

        int displayedCount = Math.Min(
            changes.Count,
            maxDisplayed);

        for (int index = 0;
             index < displayedCount;
             index++)
        {
            MoneyCandidateChange change =
                changes[index];

            Console.WriteLine(
                $"{index + 1}. " +
                $"0x{change.FirstOffset:X8} и " +
                $"0x{change.SecondOffset:X8}: " +
                $"{change.FirstValue} → " +
                $"{change.SecondValue}; " +
                $"разница: {change.Difference}");
        }

        if (changes.Count > maxDisplayed)
        {
            Console.WriteLine();
            Console.WriteLine(
                $"Показаны первые {maxDisplayed} результатов.");
        }

        Console.WriteLine();
        Console.WriteLine(
            "Результаты остаются кандидатами.");
    }

    private static void CreateGta3ComparisonReport(
    Gta3DeComparisonService comparisonService)
    {
        Console.WriteLine();
        Console.WriteLine(
            "=== GTA III DE: полный отчёт сравнения ===");

        Console.WriteLine();
        Console.WriteLine(
            "Первый файл считается состоянием ДО.");
        Console.WriteLine(
            "Второй файл считается состоянием ПОСЛЕ.");

        string beforePath = ReadPath(
            "Путь к сохранению ДО: ");

        string afterPath = ReadPath(
            "Путь к сохранению ПОСЛЕ: ");

        Gta3DeComparisonReport report =
            comparisonService.Compare(
                beforePath,
                afterPath);

        SaveComparisonResult raw =
            report.RawComparison;

        Console.WriteLine();
        Console.WriteLine("Файлы:");
        Console.WriteLine($"До:   {report.BeforePath}");
        Console.WriteLine($"После: {report.AfterPath}");

        Console.WriteLine();
        Console.WriteLine("Общее сравнение:");

        Console.WriteLine(
            $"Размер ДО: {raw.FirstFileSize:N0} байт");

        Console.WriteLine(
            $"Размер ПОСЛЕ: {raw.SecondFileSize:N0} байт");

        Console.WriteLine(
            $"Изменившихся байтов: " +
            $"{raw.ChangedBytesInCommonPart:N0}");

        Console.WriteLine(
            $"Разница размеров: " +
            $"{raw.ExtraBytes:N0} байт");

        Console.WriteLine(
            $"Изменённых диапазонов: " +
            $"{raw.TotalChangedRanges:N0}");

        Console.WriteLine();
        Console.WriteLine("Изменения денежных кандидатов:");

        if (report.MoneyChanges.Count == 0)
        {
            Console.WriteLine(
                "Изменившиеся денежные кандидаты не найдены.");
        }
        else
        {
            const int maxDisplayed = 100;

            int displayedCount = Math.Min(
                report.MoneyChanges.Count,
                maxDisplayed);

            for (int index = 0;
                 index < displayedCount;
                 index++)
            {
                MoneyCandidateChange change =
                    report.MoneyChanges[index];

                Console.WriteLine(
                    $"{index + 1}. " +
                    $"0x{change.FirstOffset:X8} и " +
                    $"0x{change.SecondOffset:X8}: " +
                    $"{change.FirstValue} → " +
                    $"{change.SecondValue}; " +
                    $"изменение: {change.Difference}");
            }

            if (report.MoneyChanges.Count >
                maxDisplayed)
            {
                Console.WriteLine();
                Console.WriteLine(
                    $"Показаны первые {maxDisplayed} результатов.");
            }
        }

        Console.WriteLine();
        Console.WriteLine(
            "Отчёт содержит подтверждённые изменения байтов " +
            "и кандидатов на денежное поле.");

        Console.WriteLine(
            "Миссии, убийства и другие показатели пока " +
            "не определяются.");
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

    private static void ReadExperimentalMoney(
    ExperimentalMoneyReader moneyReader)
    {
        Console.WriteLine();
        Console.WriteLine(
            "ВНИМАНИЕ: экспериментальное чтение.");
        Console.WriteLine(
            "Формат файла и назначение двух полей ещё не подтверждены.");

        string path = ReadPath(
            "Введи путь к копии сохранения GTA III DE: ");

        ExperimentalMoneyResult result =
            moneyReader.Read(path);

        Console.WriteLine();
        Console.WriteLine($"Файл: {result.FullPath}");
        Console.WriteLine(
            $"Размер: {result.FileSize:N0} байт");

        Console.WriteLine();
        Console.WriteLine(
            $"Кандидат 1: {result.FirstValue} " +
            $"по адресу 0x{result.FirstOffset:X8}");

        Console.WriteLine(
            $"Кандидат 2: {result.SecondValue} " +
            $"по адресу 0x{result.SecondOffset:X8}");

        Console.WriteLine();

        if (result.ValuesMatch)
        {
            Console.WriteLine("Значения совпадают.");
            Console.WriteLine(
                $"Предполагаемая сумма денег: {result.FirstValue}");
        }
        else
        {
            Console.WriteLine("Значения различаются.");
            Console.WriteLine(
                "Единую сумму денег автоматически не определяем.");
        }

        Console.WriteLine();
        Console.WriteLine(
            "Сверь результат с суммой на экране игры.");
        Console.WriteLine(
            "Совпадение двух полей не является проверкой формата файла.");
    }

    private static void SearchInteger(
    IntegerSearchService search)
    {
        string path = ReadPath(
            "Введи путь к копии сохранения: ");

        Console.Write(
            "Введи искомое целое число без пробелов: ");

        string? input = Console.ReadLine();

        if (!int.TryParse(input, out int value))
        {
            Console.WriteLine(
                "Нужно ввести целое число в диапазоне Int32.");

            return;
        }

        IReadOnlyList<int> offsets =
            search.FindInt32LittleEndian(path, value);

        Console.WriteLine();
        Console.WriteLine(
            $"Искомое значение: {value}");

        Console.WriteLine(
            "Представление: Int32, little-endian");

        Console.WriteLine(
            $"Найдено совпадений: {offsets.Count}");

        const int maxDisplayed = 100;

        int displayedCount = Math.Min(
            offsets.Count,
            maxDisplayed);

        for (int i = 0; i < displayedCount; i++)
        {
            Console.WriteLine(
                $"0x{offsets[i]:X8} ({offsets[i]})");
        }

        if (offsets.Count > maxDisplayed)
        {
            Console.WriteLine(
                $"Показаны первые {maxDisplayed} совпадений.");
        }

        Console.WriteLine();
        Console.WriteLine(
            "Совпадения — кандидаты, а не подтверждённые показатели.");

        if (offsets.Count == 0)
        {
            Console.WriteLine(
                "Отсутствие совпадений не означает, " +
                "что показателя нет в сохранении.");
        }
    }

    private static async Task RunMoneyMonitorAsync(
    SaveFileLocator saveFileLocator)
    {
        string path =
            saveFileLocator.FindLatestSave();

        Console.WriteLine();
        Console.WriteLine(
            "Автоматически выбрано сохранение:");

        Console.WriteLine(path);

        Console.WriteLine("Деньги читаются из PlayerInfo +0x00; поиск кандидатов не используется.");

        var stableReader =
            new StableSaveReader();

        var snapshotReader =
            new MoneySnapshotReader(
                stableReader);

        using var monitor =
            new Gta3DeMoneyMonitor(
                path,
                snapshotReader);


        monitor.MoneyChanged += (_, eventArgs) =>
        {
            string sign =
                eventArgs.Difference >= 0
                    ? "+"
                    : string.Empty;

            Console.WriteLine();
            Console.WriteLine(
                $"[{DateTime.Now:HH:mm:ss}] " +
                $"Деньги изменились: " +
                $"{eventArgs.Previous.Value} → " +
                $"{eventArgs.Current.Value} " +
                $"({sign}{eventArgs.Difference})");
        };

        monitor.ReadWarning += (_, message) =>
        {
            Console.WriteLine();
            Console.WriteLine($"Предупреждение: {message}");
        };

        await monitor.StartAsync();

        Console.WriteLine();
        Console.WriteLine(
            $"Мониторинг запущен.");
        Console.WriteLine(
            $"Текущие деньги: " +
            $"{monitor.LastSnapshot?.Value}");
        Console.WriteLine(
            "Нажми Q и Enter для остановки.");

        while (true)
        {
            string? input = Console.ReadLine();

            if (string.Equals(
                    input,
                    "Q",
                    StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        monitor.Stop();

        Console.WriteLine(
            "Мониторинг остановлен.");
    }


    private static void ScanMoneyCandidates(
    MoneyCandidateScanner scanner)
    {
        Console.WriteLine();
        Console.WriteLine(
            "Поиск пар одинаковых Int32 little-endian.");
        Console.WriteLine(
            "Расстояние между полями: 15 байт.");
        Console.WriteLine(
            "Результаты являются кандидатами, а не доказанными деньгами.");

        string path = ReadPath(
            "Введи путь к копии сохранения GTA III DE: ");

        IReadOnlyList<MoneyCandidate> candidates =
            scanner.FindCandidates(path);

        Console.WriteLine();
        Console.WriteLine(
            $"Найдено кандидатов: {candidates.Count}");

        if (candidates.Count == 0)
        {
            Console.WriteLine(
                "Подходящие пары не найдены.");

            return;
        }

        const int maxDisplayedCandidates = 200;

        int displayedCount = Math.Min(
            candidates.Count,
            maxDisplayedCandidates);

        for (int index = 0;
             index < displayedCount;
             index++)
        {
            MoneyCandidate candidate = candidates[index];

            Console.WriteLine(
                $"{index + 1}. " +
                $"Значение: {candidate.Value}; " +
                $"адреса: " +
                $"0x{candidate.FirstOffset:X8} и " +
                $"0x{candidate.SecondOffset:X8}; " +
                $"расстояние: {candidate.Distance}");
        }

        if (candidates.Count > maxDisplayedCandidates)
        {
            Console.WriteLine();
            Console.WriteLine(
                $"Показаны первые " +
                $"{maxDisplayedCandidates} кандидатов.");
        }

        Console.WriteLine();
        Console.WriteLine(
            "Ни один кандидат автоматически не объявлен деньгами.");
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
