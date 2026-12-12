using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using GameStatsTracker.Core.Steam;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GameStatsTracker.DevTools;

public sealed class AchievementEditorWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ISteamDataProvider _provider;
    private readonly AchievementGuideStore? _store;
    private readonly ComboBox _game = new() { ItemsSource = new[] { "GTA III — Definitive Edition (1546970)" }, SelectedIndex = 0 };
    private readonly TextBox _profile = new() { PlaceholderText = "Steam ID публичного профиля с игровой статистикой" };
    private readonly ListBox _list = new();
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsEnabled = false };
    private readonly TextBlock _condition = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Button _save = new() { Content = "Сохранить описание", IsEnabled = false };
    private readonly Button _load = new() { Content = "Загрузить из Steam" };
    private bool _changing;
    private bool _closed;
    private Row? _selected;
    private string _saved = "";
    private sealed record Row(SteamAchievement Achievement)
    {
        public override string ToString() => $"{Achievement.Title} · {Achievement.Id}";
    }

    public AchievementEditorWindow()
    {
        _provider = new SteamCommunityDataProvider(_http);
        Title = "DevTools · Описания достижений"; Width = 1080; Height = 760; MinWidth = 850; MinHeight = 550;
        string? root = AchievementGuideStore.FindWorkspace();
        if (root is not null) _store = new(Path.Combine(root, "GameStatsTracker.Desktop", "Assets", "AchievementGuides"));
        var grid = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,Auto,Auto,*,Auto"), RowSpacing = 12 };
        var top = new StackPanel { Spacing = 8, Children = { _game,
            new TextBlock { Text = "Каталог берётся из публичной статистики Steam. Личный прогресс в редактор не сохраняется.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, _profile, _load } };
        grid.Children.Add(top);
        Grid.SetRow(_status, 1); grid.Children.Add(_status);
        var body = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 20 };
        body.Children.Add(_list);
        var right = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
        right.Children.Add(_condition);
        var label = new TextBlock { Text = "Дополнительное руководство (обычный текст)" }; Grid.SetRow(label, 1); right.Children.Add(label);
        Grid.SetRow(_text, 2); right.Children.Add(_text);
        var discard = new Button { Content = "Отменить изменения" };
        discard.Click += (_, _) => { _text.Text = _saved; _save.IsEnabled = false; _status.Text = "Несохранённые изменения отменены."; };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _save, discard } };
        Grid.SetRow(actions, 3); right.Children.Add(actions);
        Grid.SetColumn(right, 1); body.Children.Add(right); Grid.SetRow(body, 3); grid.Children.Add(body);
        var path = new TextBlock { Text = _store?.GetPath(1546970) ?? "Исходники проекта не найдены. Запустите DevTools из репозитория.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Grid.SetRow(path, 4); grid.Children.Add(path); Content = grid;
        _load.IsEnabled = _store is not null;
        _load.Click += async (_, _) => await LoadAsync();
        _save.Click += (_, _) => Save();
        _list.SelectionChanged += (_, _) => Select();
        _text.TextChanged += (_, _) => _save.IsEnabled = _selected is not null && _text.Text != _saved;
        // Reuse the developer's chosen account, never a hard-coded third-party profile.
        try
        {
            string accountPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker", "steam-account.json");
            if (File.Exists(accountPath)) _profile.Text = System.Text.Json.JsonSerializer.Deserialize<string>(File.ReadAllText(accountPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        Closing += (_, e) =>
        {
            if (_selected is not null && _text.Text != _saved)
            { e.Cancel = true; _status.Text = "Есть несохранённое описание. Сохраните его или верните исходный текст перед закрытием."; }
        };
        Closed += (_, _) => { _closed = true; _lifetime.Cancel(); _http.Dispose(); };
    }

    private async Task LoadAsync()
    {
        if (_selected is not null && _text.Text != _saved) { _status.Text = "Сначала сохраните текущее описание."; return; }
        string id = _profile.Text?.Trim() ?? "";
        if (!SteamOpenId.IsSteamId(id)) { _status.Text = "Введите Steam ID64 открытого профиля (17 цифр)."; return; }
        _load.IsEnabled = false; _status.Text = "Загрузка каталога Steam…";
        try
        {
            var data = await _provider.GetAchievementsAsync(id, 1546970, _lifetime.Token);
            if (_closed) return;
            if (data.Availability != SteamDataAvailability.Available) { _status.Text = data.Message; return; }
            _changing = true; _list.ItemsSource = data.Value.Achievements.Select(a => new Row(a)).ToArray(); _selected = null; _changing = false;
            _text.Text = ""; _text.IsEnabled = false; _save.IsEnabled = false; _condition.Text = "Выберите достижение в списке.";
            _status.Text = $"Загружено достижений: {data.Value.Achievements.Count}. После сохранения пересоберите Desktop, чтобы включить описания в приложение.";
        }
        catch (Exception ex) when (ex is SteamCommunityException or HttpRequestException or OperationCanceledException)
        { if (!_closed) _status.Text = ex is SteamCommunityException ? ex.Message : "Не удалось загрузить каталог. Проверьте сеть и приватность профиля."; }
        finally { if (!_closed) _load.IsEnabled = true; }
    }

    private void Select()
    {
        if (_changing) return;
        if (_selected is not null && _text.Text != _saved)
        {
            _changing = true; _list.SelectedItem = _selected; _changing = false;
            _status.Text = "Сначала сохраните текущее описание."; return;
        }
        if (_list.SelectedItem is not Row row || _store is null) return;
        try
        {
            string text = _store.Read(1546970).Achievements.GetValueOrDefault(row.Achievement.Id) ?? "";
            _selected = row; _saved = text; _text.Text = text; _text.IsEnabled = true; _save.IsEnabled = false;
            _condition.Text = row.Achievement.Title + "\n" + row.Achievement.Description + "\nAPI ID: " + row.Achievement.Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { _status.Text = "Не удалось прочитать JSON: " + ex.Message; }
    }

    private void Save()
    {
        if (_selected is null || _store is null) return;
        try
        {
            _store.Save(1546970, _selected.Achievement.Id, _text.Text ?? "");
            _saved = _text.Text ?? ""; _save.IsEnabled = false;
            _status.Text = "Описание сохранено в JSON. Пересоберите Desktop для публикации пользователям.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { _status.Text = "Ошибка сохранения: " + ex.Message; }
    }
}
