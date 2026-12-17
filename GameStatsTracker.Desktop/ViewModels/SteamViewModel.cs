using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Steam;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class SteamViewModel : ObservableObject, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly ISteamDataProvider _provider;
    private readonly SteamImageCache _images;
    private readonly AchievementGuideCatalog _guides = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _accountPath;
    private readonly int _appId;
    private string? _steamId;
    private bool _disposed;
    [ObservableProperty] private string account = "Вход в Steam не выполнен";
    [ObservableProperty] private string status = "Войдите через Steam. Для загрузки достижений профиль и игровая информация должны быть открытыми.";
    [ObservableProperty] private string steamIdDisplay = "";
    [ObservableProperty] private string profileStatus = "";
    [ObservableProperty] private Bitmap? avatar;
    [ObservableProperty] private string progress = "—";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(SignOutCommand), nameof(RefreshCommand))]
    private bool isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand), nameof(RefreshCommand), nameof(OpenProfileCommand))]
    private bool isSignedIn;
    public bool IsSignedOut => !IsSignedIn;
    public ObservableCollection<SteamAchievementViewModel> Achievements { get; } = [];
    public event Action? AchievementsChanged;
    private GameStatsTracker.Games.Gta3De.Models.DetailedStatisticsSnapshot? _statistics;
    private readonly System.Collections.Generic.Dictionary<string, SteamAchievementViewModel> _missionPlaceholders = [];

    public void ApplyStatistics(GameStatsTracker.Games.Gta3De.Models.DetailedStatisticsSnapshot snapshot)
    {
        if (_appId != SteamApiClient.Gta3AppId) return;
        _statistics = snapshot;
        foreach (var row in Achievements.Concat(_missionPlaceholders.Values)) ApplyStatistic(row);
    }

    private void ApplyStatistic(SteamAchievementViewModel row)
    {
        var binding = _appId == SteamApiClient.Gta3AppId ? _guides.GetStatisticBinding(_appId, row.Definition.Id) : null;
        var value = binding is null ? null : _statistics?.Rows.FirstOrDefault(r => r.Id == binding.StatisticId)?.Value;
        row.ApplyStatistic(binding, value, _statistics?.Source ?? "Ожидание статистики игры");
    }

    private SteamAchievementViewModel MissionPlaceholder(string id)
    {
        if (!_missionPlaceholders.TryGetValue(id, out var row))
        {
            row = new(new(id, id, "Войдите в Steam и загрузите достижения для проверки статуса.", "", "", null, null), _guides.GetDescription(_appId, id));
            _missionPlaceholders[id] = row;
        }
        ApplyStatistic(row);
        return row;
    }
    public System.Collections.Generic.IReadOnlyList<SteamAchievementViewModel> GetMissionAchievements(string missionId) =>
        _guides.GetAchievementsForMission(_appId, missionId)
            .Select(id => Achievements.FirstOrDefault(a => a.Definition.Id == id) ??
                MissionPlaceholder(id)).ToArray();

    public SteamViewModel(ISteamDataProvider? provider = null, string? storageDirectory = null, HttpClient? http = null, int appId = SteamApiClient.Gta3AppId)
    {
        _appId = appId;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        string directory = storageDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker");
        _accountPath = Path.Combine(directory, "steam-account.json");
        _provider = provider ?? new CachedSteamDataProvider(new SteamCommunityDataProvider(_http), Path.Combine(directory, "SteamCache", "community-v1"));
        _images = new(_http, Path.Combine(directory, "SteamCache", "images"));
        var guideUri = new Uri($"avares://GameStatsTracker.Desktop/Assets/AchievementGuides/{appId}.json");
        if (AssetLoader.Exists(guideUri))
        {
            using var stream = AssetLoader.Open(guideUri);
            _guides.Load(stream);
        }
        try
        {
            if (File.Exists(_accountPath))
            {
                string? id = JsonSerializer.Deserialize<string>(File.ReadAllText(_accountPath));
                if (id is not null && SteamOpenId.IsSteamId(id)) SetAccount(id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Status = "Не удалось прочитать сохранённый Steam ID. Войдите заново."; }
    }

    public Task InitializeAsync() => IsSignedIn ? LoadAchievementsAsync(false) : Task.CompletedTask;
    private bool CanSignIn() => !IsSignedIn && !IsBusy && !_disposed;
    private bool CanRefresh() => IsSignedIn && !IsBusy && !_disposed;

    private void SetAccount(string? id)
    {
        _steamId = id; IsSignedIn = id is not null;
        Account = id is null ? "Вход в Steam не выполнен" : $"Steam ID: {id}";
        SteamIdDisplay = id ?? "";
        ProfileStatus = "";
        Avatar?.Dispose(); Avatar = null;
    }

    private async Task RefreshProfileAsync()
    {
        string? id = _steamId;
        if (id is null || _disposed) return;
        try
        {
            var profile = await _provider.GetProfileAsync(id, _lifetime.Token);
            if (_disposed || _steamId != id) return;
            Account = profile.Value.Nickname;
            ProfileStatus = profile.IsStale ? profile.Message ?? "Сохранённый профиль" : profile.Value.IsPublic ? "Открытый профиль" : "Профиль закрыт";
            byte[]? bytes = await _images.GetAsync(profile.Value.AvatarUrl, _lifetime.Token);
            if (_disposed || _steamId != id || bytes is null) return;
            using var stream = new MemoryStream(bytes);
            var bitmap = Bitmap.DecodeToWidth(stream, 64);
            Avatar?.Dispose(); Avatar = bitmap;
        }
        catch (Exception ex) when (ex is SteamCommunityException or HttpRequestException or OperationCanceledException or ArgumentException or IOException)
        { if (!_disposed) ProfileStatus = ex is SteamCommunityException ? ex.Message : "Не удалось обновить профиль или аватар. Показаны последние доступные данные."; }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || _disposed) return;
        IsBusy = true;
        bool signedIn = false;
        try
        {
            Status = "Подтвердите вход на официальной странице Steam в браузере (ожидание до 5 минут).";
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
            string id = await new SteamOpenId(_http).SignInAsync(linked.Token);
            if (_disposed) return;
            SetAccount(id);
            signedIn = true;
            ClearAchievements();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_accountPath)!);
                // Public identifier only; not a persistent Steam session or credential.
                File.WriteAllText(_accountPath, JsonSerializer.Serialize(id));
                Status = "Вход выполнен. Загружаем профиль и достижения…";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Status = "Вход выполнен, но Steam ID не удалось сохранить на диск."; }
        }
        catch (OperationCanceledException) { if (!_disposed) Status = "Вход отменён или время ожидания истекло."; }
        catch (Exception) { if (!_disposed) Status = "Не удалось выполнить вход в Steam. Проверьте браузер, сеть и разрешение локального подключения, затем повторите вход."; }
        finally { IsBusy = false; }
        if (signedIn && !_disposed) await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private void SignOut()
    {
        if (IsBusy || _disposed) return;
        try { if (File.Exists(_accountPath)) File.Delete(_accountPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status = "Не удалось удалить сохранённый Steam ID. Проверьте доступ к файлу и повторите выход."; return; }
        SetAccount(null); ClearAchievements();
        Status = "Вы вышли из аккаунта в приложении. Сеанс Steam в браузере не изменён.";
    }

    [RelayCommand(CanExecute = nameof(IsSignedIn))]
    private void OpenProfile() => OpenUrl($"https://steamcommunity.com/profiles/{_steamId}/");

    [RelayCommand]
    private void OpenPrivacySettings() => OpenUrl("https://steamcommunity.com/my/edit/settings");

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { Status = "Не удалось открыть браузер. Откройте настройки профиля на steamcommunity.com."; }
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadAchievementsAsync(true);

    private async Task LoadAchievementsAsync(bool forceRefresh)
    {
        if (!CanRefresh()) return;
        IsBusy = true;
        Status = "Загрузка достижений Steam…";
        try
        {
            await RefreshProfileAsync();
            var data = forceRefresh
                ? await _provider.RefreshAchievementsAsync(_steamId!, _appId, _lifetime.Token)
                : await _provider.GetAchievementsAsync(_steamId!, _appId, _lifetime.Token);
            if (_disposed) return;
            var result = data.Value;
            ClearAchievements();
            foreach (var achievement in result.Achievements)
            {
                var row = new SteamAchievementViewModel(achievement, _guides.GetDescription(_appId, achievement.Id));
                ApplyStatistic(row);
                Achievements.Add(row);
            }
            AchievementsChanged?.Invoke();
            int unlocked = 0, known = 0;
            foreach (var row in Achievements) { if (row.Definition.IsUnlocked.HasValue) known++; if (row.Definition.IsUnlocked == true) unlocked++; }
            Progress = known == Achievements.Count && known > 0 ? $"Получено {unlocked} из {Achievements.Count}" : $"Достижений: {Achievements.Count} · личный прогресс неизвестен";
            Status = data.Message ?? result.Warning ?? $"Данные от {data.RetrievedAt.ToLocalTime():dd.MM.yyyy HH:mm:ss}. Время получения указано в вашем часовом поясе. Кнопка обновления запрашивает данные Steam заново; публикация новых достижений в Steam Community может задерживаться.";
            if (data.IsStale) Progress += " · сохранённые данные";
            // A broken icon must not prevent the rest of the catalogue from loading.
            using var parallelism = new SemaphoreSlim(4);
            var tasks = new System.Collections.Generic.List<Task>();
            foreach (var row in Achievements) tasks.Add(LoadIconAsync(row, parallelism));
            await Task.WhenAll(tasks);
            int missing = 0;
            foreach (var row in Achievements) if (row.Icon is null) missing++;
            if (!_disposed && missing > 0) Status += $" Не удалось загрузить иконки: {missing}. Повторите обновление.";
        }
        catch (OperationCanceledException) { if (!_disposed) SetLoadError("Steam не ответил вовремя. Повторите обновление позже."); }
        catch (SteamCommunityException ex) { if (!_disposed) SetLoadError(ex.Message); }
        catch (Exception) { if (!_disposed) SetLoadError("Не удалось загрузить достижения Steam Community. Проверьте сеть и повторите позже."); }
        finally { IsBusy = false; }
    }

    private void SetLoadError(string message) => Status = message + (Achievements.Count > 0 ? " Показаны ранее загруженные данные; текущий прогресс не подтверждён." : "");

    private async Task LoadIconAsync(SteamAchievementViewModel row, SemaphoreSlim parallelism)
    {
        await parallelism.WaitAsync(_lifetime.Token);
        try
        {
            string url = row.Definition.IsUnlocked == true ? row.Definition.IconUrl : row.Definition.GrayIconUrl;
            byte[]? data = await _images.GetAsync(url, _lifetime.Token);
            if (_disposed || data is null) return;
            using var stream = new MemoryStream(data);
            row.Icon = Bitmap.DecodeToWidth(stream, 64);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ArgumentException or IOException) { }
        finally { parallelism.Release(); }
    }

    private void ClearAchievements()
    {
        foreach (var row in Achievements) row.Icon?.Dispose();
        Achievements.Clear(); Progress = "—";
        AchievementsChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _lifetime.Cancel(); if (_ownsHttp) _http.Dispose(); ClearAchievements();
        Avatar?.Dispose(); Avatar = null;
    }
}

public partial class SteamAchievementViewModel(SteamAchievement definition, string? guide = null) : ObservableObject
{
    [ObservableProperty] private bool hasStatisticProgress;
    [ObservableProperty] private double statisticPercent;
    [ObservableProperty] private string statisticProgress = "";
    [ObservableProperty] private string statisticSource = "";

    public void ApplyStatistic(AchievementStatisticBinding? binding, decimal? current, string source)
    {
        HasStatisticProgress = binding is not null;
        StatisticSource = source;
        StatisticPercent = 0;
        StatisticProgress = "";
        if (binding is null) return;
        if (binding.Target <= 0 || current is null or < 0)
        {
            StatisticProgress = $"Нет данных / {binding.Target:0.##} · прогресс неизвестен";
            return;
        }
        decimal capped = Math.Min(current.Value, binding.Target);
        decimal percent = capped / binding.Target * 100m;
        StatisticPercent = (double)percent;
        StatisticProgress = $"{capped:0.##}/{binding.Target:0.##} — {percent:0.##}% выполнено";
    }
    public SteamAchievement Definition { get; } = definition;
    public string Guide { get; } = guide ?? "Дополнительное руководство для этого достижения пока не добавлено. Условие получения из Steam указано выше.";
    [ObservableProperty] private Bitmap? icon;
    public string Color => Definition.IsUnlocked == true ? "#75D99A" : "#8F96A3";
    public string UnlockStatus => Definition.IsUnlocked switch
    {
        true => Definition.UnlockedAt is { } time ? $"Получено {time.ToLocalTime():dd.MM.yyyy HH:mm:ss}" : "Получено · Steam не указал время",
        false => "Не получено",
        null => "Статус неизвестен"
    };
}
