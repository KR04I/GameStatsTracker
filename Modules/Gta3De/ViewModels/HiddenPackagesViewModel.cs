using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class HiddenPackagesViewModel : ObservableObject
{
    [ObservableProperty]
    private string progress = "— / 100";

    [ObservableProperty]
    private string status = "Сохранение ещё не прочитано";

    [ObservableProperty]
    private string source = "";

    public ObservableCollection<HiddenPackageRow> Packages { get; } = new();

    public void Apply(Gta3DeHiddenPackageSnapshot snapshot, bool live = false)
    {
        if (Packages.Count != snapshot.Packages.Count ||
            Packages.Where((row, i) => row.Number != snapshot.Packages[i].Number ||
                row.IsCollected != snapshot.Packages[i].IsCollected).Any())
        {
            Packages.Clear();
            foreach (var package in snapshot.Packages) Packages.Add(new HiddenPackageRow(package));
        }
        Progress = $"{snapshot.CollectedCount} / {snapshot.TotalCount}";
        Source = $"{snapshot.FullPath} · {snapshot.Source}";
        Status = live ? $"В реальном времени · память игры · {snapshot.LastWriteTimeUtc.ToLocalTime():HH:mm:ss} · опрос 250 мс" :
            $"Обновлено по сохранению {snapshot.LastWriteTimeUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}. " +
            "Автопроверка каждые 2 секунды.";
    }

    public void SetError(string error)
    {
        Packages.Clear();
        Progress = "— / 100";
        Source = "";
        Status = error;
    }
}

public sealed class HiddenPackageRow(HiddenPackageProgress package)
{
    public bool IsCollected => package.IsCollected;
    public int Number => package.Number;
    public string Island => package.Number <= 33 ? "Portland" :
        package.Number <= 69 ? "Staunton Island" : "Shoreside Vale";
    public string State => package.IsCollected ? "✓ Собран" : "Не собран";
    public string StateColor => package.IsCollected ? "#75D99A" : "#AEB4C0";
    public string Coordinates => string.Create(CultureInfo.InvariantCulture,
        $"X {package.X:0.####}   Y {package.Y:0.####}   Z {package.Z:0.####}");
}
