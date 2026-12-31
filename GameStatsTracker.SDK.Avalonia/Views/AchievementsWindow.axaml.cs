using Avalonia.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.IO;
using System.Text.Json;
using Avalonia.Interactivity;
using Avalonia.Media;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Core;
using GameStatsTracker.Desktop.ViewModels;

namespace GameStatsTracker.Desktop.Views;

public partial class AchievementsWindow : Window
{
    private SteamViewModel? _steam;
    private IReadOnlyList<SteamAchievementViewModel> _rows = [];
    private bool _changing;
    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
    private sealed record Choice(AchievementRoute? Route, string Title)
    {
        public override string ToString() => Title;
    }
    private bool _initialized, _loadingRarity;
    private static bool English => TrackerLanguage.Code == "en";
    private IReadOnlyDictionary<string, double>? _rarity;
    private AchievementRoute? Group => (RoutePicker.SelectedItem as Choice)?.Route;
    private AchievementOrder Order => (AchievementOrder)SortPicker.SelectedIndex;

    public AchievementsWindow()
    {
        InitializeComponent();
        Details.DataContext = null;
        ToolTip.SetTip(ResultCount, "Уникальные достижения по фильтрам. Повторные шаги в других этапах не увеличивают итог.");
        RowsList.SelectionChanged += (_, _) => ShowSelection();
        RoutePicker.SelectionChanged += (_, _) =>
        {
            if (_changing) return;
            _collapsed.Clear();
            Filter();
        };
        SortPicker.SelectionChanged += (_, _) => SortChanged();
        ((Control)Content!).AttachedToVisualTree += (_, _) =>
        {
            TrackerLanguage.Changed += LanguageChanged;
            TrackerLanguage.TranslationReady += OnTranslated;
            LanguageChanged();
        };
        ((Control)Content!).DetachedFromVisualTree += (_, _) =>
        {
            TrackerLanguage.Changed -= LanguageChanged;
            TrackerLanguage.TranslationReady -= OnTranslated;
        };
        Search.TextChanging += (_, _) => _collapsed.Clear();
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
        if (_steam is not null)
        {
            _steam.AchievementsChanged -= Reload;
            _steam.StatisticOrderChanged -= UpdateProgressOrder;
        }
        _initialized = false;
        _collapsed.Clear();
        _rarity = null;
        _loadingRarity = false;
        _steam = steam;
        if (_steam is not null)
        {
            _steam.AchievementsChanged += Reload;
            _steam.StatisticOrderChanged += UpdateProgressOrder;
        }
        Reload();
    }

    private void LanguageChanged()
    {
        Reload();
        if (_steam is not null) _ = _steam.PrepareCatalogAsync(_rows);
    }

    private void OnTranslated(string? text)
    {
        if (_steam is null) return;
        // Rebuild only when the translated string affects a composed heading, sorting or an active query.
        if (text is null || _steam.Routes.Items.Any(r => r.Title == text) || Group?.Stages.Any(s => s.Title == text) == true)
            Reload();
        else if ((Order == AchievementOrder.Title || !string.IsNullOrWhiteSpace(Search.Text)) &&
                 _rows.Any(r => r.Definition.Title == text || r.Definition.Description == text)) Filter(onlyIfReordered: true);
        else if (RowsList.SelectedItem is RouteRow { MissionTitle: { } mission } && mission == text) ShowSelection();
    }

    private void UpdateProgressOrder()
    {
        if (Order == AchievementOrder.Progress) Filter(onlyIfReordered: true);
    }

    private async void SortChanged()
    {
        if (_changing) return;
        Filter();
        if (Order != AchievementOrder.Rarity || _steam is not { } vm || _rarity is not null || _loadingRarity) return;
        _loadingRarity = true;
        SortHint.Text = "Получаем проценты Steam…";
        try
        {
            var data = await vm.GetRarityAsync();
            if (_steam == vm && data.Count != 0) _rarity = data;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException) { }
        finally
        {
            if (_steam == vm)
            {
                _loadingRarity = false;
                if (Order == AchievementOrder.Rarity) Filter();
            }
        }
    }

    private void Reload()
    {
        _rows = _steam?.GetBrowserRows() ?? [];
        var routes = _steam?.Routes ?? new();
        string? previous = _initialized ? Group?.Id : routes.DefaultId;
        _changing = true;
        try
        {
            var choices = routes.Items.Select(r => new Choice(r, AchievementRoutes.Localize(r.Title, r.TitleEn, English)))
                .Prepend(new Choice(null, TrackerLanguage.Text("Без группировки"))).ToArray();
            RoutePicker.ItemsSource = choices;
            RoutePicker.SelectedItem = choices.FirstOrDefault(c => c.Route?.Id == previous) ?? choices[0];
            bool available = routes.Items.Count > 0;
            RoutePicker.IsEnabled = RecommendedOrder.IsEnabled = available;
            if (!_initialized || !available && Order == AchievementOrder.Recommended)
                SortPicker.SelectedIndex = Group is null ? 0 : 1;
            _initialized = _steam is not null;
        }
        finally { _changing = false; }
        OfflineLabel.IsVisible = _rows.Count > 0 && !ReferenceEquals(_rows, _steam?.Achievements);
        ProgressLabel.IsVisible = !OfflineLabel.IsVisible && _rows.Count > 0;
        Filter();
    }

    private void Filter() => Filter(false);

    private void Filter(bool onlyIfReordered)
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
                info.Id.Contains(query, StringComparison.OrdinalIgnoreCase) || info.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                TrackerLanguage.Text(info.Title, false).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                TrackerLanguage.Text(info.Description, false).Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var id = (Details.DataContext as SteamAchievementViewModel)?.Definition.Id;
        var stage = (RowsList.SelectedItem as RouteRow)?.Header.Id;
        var filtered = _rows.Where(Matches).DistinctBy(x => x.Definition.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var routes = _steam?.Routes;
        var recommended = Group ?? routes?.Items.FirstOrDefault(r => r.Id == routes.DefaultId) ?? routes?.Items.FirstOrDefault();
        var items = AchievementRouteBrowser.Build(filtered, Group, recommended, Order, _collapsed, English, _rarity,
            Group is null ? null : _steam?.RouteMissionTitles());
        if (onlyIfReordered && RowsList.Items.Cast<object>().SequenceEqual(items)) return;
        bool Same(object item) => id is not null && string.Equals(Row(item)?.Definition.Id, id, StringComparison.OrdinalIgnoreCase);
        _changing = true;
        try
        {
            RowsList.ItemsSource = items;
            RowsList.SelectedItem = items.FirstOrDefault(x => x is RouteRow r && r.Header.Id == stage && Same(x))
                ?? items.FirstOrDefault(Same) ?? items.FirstOrDefault(x => Row(x) is not null);
        }
        finally { _changing = false; }
        ResultCount.Text = $"Показано: {filtered.Length} из {_rows.Count}";
        SortHint.IsVisible = Order == AchievementOrder.Rarity;
        SortHint.Text = _loadingRarity ? "Получаем проценты Steam…" :
            _rarity is null || !filtered.Any(x => _rarity.ContainsKey(x.Definition.Id)) ? "Нет данных о редкости. Сохранён исходный порядок." :
            "От самых редких · без данных в конце";
        ResetFilters.IsEnabled = query.Length != 0 || StatusFilter.SelectedIndex > 0 || GuideFilter.SelectedIndex > 0 || TagFilter.IsActive;
        EmptyList.IsVisible = filtered.Length == 0;
        EmptyList.Text = _rows.Count == 0 ? "Список достижений пока недоступен." : "Нет совпадений.";
        EmptyDetail.Text = _rows.Count == 0 ? "Здесь появятся условия Steam и руководства после загрузки достижений." :
            filtered.Length == 0 ? "Измените запрос или сбросьте фильтры." : "Раскройте этап и выберите достижение.";
        ShowSelection();
    }

    private void ToggleStage(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RouteHeader header }) return;
        if (!_collapsed.Add(header.Id)) _collapsed.Remove(header.Id);
        Filter();
        var updated = RowsList.Items.OfType<RouteHeader>().FirstOrDefault(h => h.Id == header.Id);
        if (updated is not null) RowsList.ScrollIntoView(updated);
        args.Handled = true;
    }

    private static SteamAchievementViewModel? Row(object? value) => value is RouteRow r ? r.Achievement : value as SteamAchievementViewModel;

    private void ShowSelection()
    {
        if (_changing) return;
        var row = Row(RowsList.SelectedItem);
        Details.DataContext = row;
        Details.IsVisible = row is not null;
        StageInfo.IsVisible = RowsList.SelectedItem is RouteRow { Bound: true };
        StageNote.Text = StageAction.Text = "";
        if (RowsList.SelectedItem is RouteRow step)
        {
            StageAction.Text = $"{step.Header.Title} · {step.ActionText}";
            StageAction.Foreground = Brush.Parse(step.Accent);
            StageNote.Text = step.Note;
            StageNote.IsVisible = step.HasNote;
        }
        if (Order == AchievementOrder.Rarity && row is not null && _rarity?.TryGetValue(row.Definition.Id, out double percent) == true)
            SortHint.Text = $"Получили в Steam: {percent:0.##}% · от самых редких";
        else if (Order == AchievementOrder.Rarity && _rarity is not null) SortHint.Text = "Редкость неизвестна · без данных в конце";
        EmptyDetail.IsVisible = !Details.IsVisible;
    }
}
