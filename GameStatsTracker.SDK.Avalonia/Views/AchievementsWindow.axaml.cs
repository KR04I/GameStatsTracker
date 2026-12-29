using Avalonia.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class AchievementsWindow : Window
{
    private SteamViewModel? _steam;
    private IReadOnlyList<SteamAchievementViewModel> _rows = [];
    private bool _changing;

    public AchievementsWindow()
    {
        InitializeComponent();
        Details.DataContext = null;
        RowsList.SelectionChanged += (_, _) => ShowSelection();
        Search.TextChanged += (_, _) => Filter();
        StatusFilter.SelectionChanged += (_, _) => Filter();
        GuideFilter.SelectionChanged += (_, _) => Filter();
        TagFilter.Changed += Filter;
        ResetFilters.Click += (_, _) =>
        {
            _changing = true;
            Search.Text = "";
            StatusFilter.SelectedIndex = GuideFilter.SelectedIndex = 0;
            TagFilter.Reset();
            _changing = false;
            Filter();
        };
        DataContextChanged += (_, _) => Observe(DataContext as SteamViewModel);
        Closed += (_, _) => Observe(null);
    }

    private void Observe(SteamViewModel? steam)
    {
        if (_steam is not null) _steam.AchievementsChanged -= Reload;
        _steam = steam;
        if (_steam is not null) _steam.AchievementsChanged += Reload;
        Reload();
    }

    private void Reload()
    {
        _rows = _steam?.GetBrowserRows() ?? [];
        OfflineLabel.IsVisible = _rows.Count > 0 && !ReferenceEquals(_rows, _steam?.Achievements);
        ProgressLabel.IsVisible = !OfflineLabel.IsVisible && _rows.Count > 0;
        Filter();
    }

    private void Filter()
    {
        if (_changing) return;
        string query = Search.Text?.Trim() ?? "";
        bool Matches(SteamAchievementViewModel row)
        {
            var info = row.Definition;
            bool statusMatches = StatusFilter.SelectedIndex switch
            {
                1 => info.IsUnlocked == true,
                2 => info.IsUnlocked == false,
                3 => !info.IsUnlocked.HasValue,
                _ => true
            };
            bool guideMatches = GuideFilter.SelectedIndex switch { 1 => row.HasGuide, 2 => !row.HasGuide, _ => true };
            return statusMatches && guideMatches && TagFilter.Matches(row.Tags) &&
                (query.Length == 0 || info.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                info.Id.Contains(query, StringComparison.OrdinalIgnoreCase) || info.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var id = (RowsList.SelectedItem as SteamAchievementViewModel)?.Definition.Id;
        var filtered = _rows.Where(Matches).ToArray();
        _changing = true;
        try
        {
            RowsList.ItemsSource = filtered;
            RowsList.SelectedItem = filtered.FirstOrDefault(r => string.Equals(r.Definition.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? filtered.FirstOrDefault();
        }
        finally { _changing = false; }
        ResultCount.Text = $"Показано: {filtered.Length} из {_rows.Count}";
        ResetFilters.IsEnabled = query.Length != 0 || StatusFilter.SelectedIndex > 0 || GuideFilter.SelectedIndex > 0 || TagFilter.IsActive;
        EmptyList.IsVisible = filtered.Length == 0;
        EmptyList.Text = _rows.Count == 0 ? "Список достижений пока недоступен." : "Нет совпадений.";
        EmptyDetail.Text = _rows.Count == 0 ? "Здесь появятся условия Steam и руководства после загрузки достижений." : "Измените запрос или сбросьте фильтры.";
        ShowSelection();
    }

    private void ShowSelection()
    {
        if (_changing) return;
        Details.DataContext = RowsList.SelectedItem;
        Details.IsVisible = RowsList.SelectedItem is not null;
        EmptyDetail.IsVisible = !Details.IsVisible;
    }
}
