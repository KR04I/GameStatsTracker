using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Readers;

namespace GameStatsTracker.Desktop.ViewModels;

public sealed record DetailedStatisticRow(string Text, string? Note);

public sealed partial class DetailedStatisticsViewModel : ObservableObject
{
    [ObservableProperty] private string source = "Ожидание данных игры";
    [ObservableProperty] private IReadOnlyList<DetailedStatisticRow> rows = [];

    public DetailedStatisticsViewModel() => Apply(Gta3DeDetailedStatisticsReader.Empty(Source));

    public void Apply(DetailedStatisticsSnapshot snapshot)
    {
        Source = snapshot.Source;
        var rows = snapshot.Rows.Select(row => new DetailedStatisticRow(
            row.Name + " — " + (row.Value is { } value
                ? value.ToString(row.Percent ? "0.##" : "N0", CultureInfo.GetCultureInfo("ru-RU")) + (row.Percent ? " %" : "")
                : "нет данных"), row.Note)).ToArray();
        if (!Rows.SequenceEqual(rows)) Rows = rows;
    }
}
