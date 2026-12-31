using GameStatsTracker.Core.Statistics;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Services;

namespace GameStatsTracker.Desktop.ViewModels;

public sealed partial class MissionRowViewModel(MissionDefinition definition) : ObservableObject
{
    public MissionDefinition Definition { get; } = definition;
    public ObservableCollection<SteamAchievementViewModel> Achievements { get; } = [];
    [ObservableProperty] private string status = "Нет данных";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCounter))] private string counter = "";
    public bool HasCounter => Counter.Length > 0;
    [ObservableProperty] private string indicator = "—";
    [ObservableProperty] private IBrush color = Brushes.Gray;
    public void Apply(MissionProgress? progress)
    {
        bool? completed = progress?.IsCompleted;
        int goal = Definition.Required;
        Counter = progress?.Value switch
        {
            int value when goal > 1 && value > goal => $"{goal}/{goal} · всего {value}",
            int value when goal > 1 => $"{value}/{goal}",
            _ => ""
        };
        Status = completed switch { true => "Пройдено", false => "Не пройдено", _ => "Нет данных" };
        Indicator = completed switch { true => "✓", false => "✗", _ => "—" };
        Color = new SolidColorBrush(global::Avalonia.Media.Color.Parse(completed switch
        { true => "#75D99A", false => "#FF647C", _ => "#8F96A3" }));
    }
}

public sealed record MissionGroupViewModel(string Title, IReadOnlyList<MissionRowViewModel> Missions);

public sealed partial class MissionsViewModel : ObservableObject
{
    public IReadOnlyList<MissionRowViewModel> Rows { get; }
    public IReadOnlyList<MissionGroupViewModel> Groups { get; }
    [ObservableProperty] private string status = "Нет актуальных данных игры";
    [ObservableProperty] private string progress = "—";
    [ObservableProperty] private string compactProgress = "—";
    public MissionsViewModel(GameObjectCatalog? catalog = null)
    {
        var content = catalog?.Objects.Where(o => o.Kind == "mission").ToDictionary(o => o.ObjectId);
        Rows = Gta3DeMissionCatalog.All.Select(m =>
        {
            var o = content?.GetValueOrDefault(m.Id);
            string prefix = m.Contact + " — ";
            var title = o?.Title ?? m.Title;
            if (title.StartsWith(prefix, System.StringComparison.Ordinal)) title = title[prefix.Length..];
            return new MissionRowViewModel(m with { Title = title, Note = o?.Description ?? m.Note });
        }).ToArray();
        Groups = Rows.GroupBy(m => (m.Definition.Category, m.Definition.Contact))
            .Select(g => new MissionGroupViewModel(g.Key.Category + " · " + g.Key.Contact, g.ToArray())).ToArray();
    }
    public void Apply(MissionSnapshot snapshot)
    {
        var values = snapshot.Missions.ToDictionary(m => m.Definition.Id);
        foreach (var row in Rows) row.Apply(values.GetValueOrDefault(row.Definition.Id));
        int known = snapshot.Missions.Count(m => m.IsCompleted.HasValue);
        int completed = snapshot.Missions.Count(m => m.IsCompleted == true);
        CompactProgress = known == 0 ? "—" : $"{completed}/{Rows.Count}";
        Progress = $"Пройдено {completed} / {Rows.Count} · нет данных: {Rows.Count - known}";
        Status = snapshot.Source;
    }
    public void SetUnavailable(string message)
    {
        foreach (var row in Rows) row.Apply(null);
        CompactProgress = Progress = "—"; Status = message;
    }
}
