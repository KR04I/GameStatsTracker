namespace GameStatsTracker.Core.Services;

public sealed class SaveFileReader
{
    private const long MaxFileSize = 64L * 1024 * 1024;

    public byte[] Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(
                "Путь к файлу не указан.");
        }

        string fullPath = Path.GetFullPath(path);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                "Файл не найден.",
                fullPath);
        }

        var fileInfo = new FileInfo(fullPath);

        if (fileInfo.Length == 0)
        {
            throw new InvalidDataException(
                "Файл пуст.");
        }

        if (fileInfo.Length > MaxFileSize)
        {
            throw new InvalidDataException(
                "Файл больше 64 МиБ. " +
                "Для исследовательского прототипа установлен лимит.");
        }

        return File.ReadAllBytes(fullPath);
    }
}
