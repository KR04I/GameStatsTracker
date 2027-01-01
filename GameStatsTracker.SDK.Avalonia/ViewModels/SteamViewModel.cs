using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Core;
using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Maps.Avalonia;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class SteamViewModel : ObservableObject, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly ISteamDataProvider _provider;
    private readonly SteamImageCache _images;
    private readonly HashSet<SteamAchievementViewModel> _loadingCatalogIcons = [];
    private readonly AchievementGuideCatalog _guides = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _accountPath;
    private readonly int _appId;
    private string? _steamId;
    private bool _disposed;
    private bool _reloadAccount;
    private static event Action<SteamViewModel, string?>? AccountChanged;

    private async void SharedAccountChanged(SteamViewModel sender, string? id)
    {
        if (ReferenceEquals(sender, this) || _disposed || !string.Equals(sender._accountPath, _accountPath, StringComparison.OrdinalIgnoreCase)) return;
        SetAccount(id); ClearAchievements();
        if (_appId <= 0) Status = "";
        if (id is not null)
        {
            if (IsBusy) _reloadAccount = true;
            else await InitializeAsync();
        }
    }
    [ObservableProperty] private string account = "Вход в Steam не выполнен";
    [ObservableProperty] private string status = "Войдите через Steam. Для загрузки достижений профиль и игровая информация должны быть открытыми.";
    [ObservableProperty] private string steamIdDisplay = "";
    [ObservableProperty] private string profileStatus = "";
    [ObservableProperty] private Bitmap? avatar;
    [ObservableProperty] private string progress = "—";
    [ObservableProperty] private bool hasOverallProgress;
    [ObservableProperty] private double overallPercent;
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
    public int AppId => _appId;
    private IReadOnlyDictionary<string,decimal?>? _statistics;
    private string _source = "Ожидание статистики игры";
    private readonly string? _gameDirectory;
    private readonly System.Collections.Generic.Dictionary<string, SteamAchievementViewModel> _missionPlaceholders = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Generic.Dictionary<string, SteamAchievement> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (MapAchievementGuide Guide, MapProject Project)> _packageGuides = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string MapId, AchievementRoutes Routes)> _routeOverrides = [];
    public AchievementRoutes Routes => _routeOverrides.LastOrDefault().Routes ?? _guides.GetRoutes(_appId);
    private Dictionary<string, string>? _missionTitles;
    public void SetRouteMissionTitles(IReadOnlyDictionary<string, string> titles) => _missionTitles = new(titles, StringComparer.Ordinal);
    internal IReadOnlyList<RouteProgress> LocalSteps { get; private set; } = [];
    internal event Action? RouteProgressChanged;
    public void ApplyRouteProgress(IEnumerable<RouteProgress> steps)
    {
        var current = steps.ToArray();
        if (current.Length == LocalSteps.Count && current.Zip(LocalSteps).All(pair => pair.First.SameProgress(pair.Second))) return;
        LocalSteps = current;
        RouteProgressChanged?.Invoke();
    }
    internal IReadOnlyDictionary<string, string> RouteMissionTitles()
    {
        if (_missionTitles is not null) return _missionTitles;
        _missionTitles = new(StringComparer.Ordinal);
        if (_gameDirectory is null) return _missionTitles;
        var path = Path.Combine(_gameDirectory, "game.gstproj");
        if (!File.Exists(path)) return _missionTitles;
        try
        {
            var game = GameStatsTracker.SDK.GameProject.Read(path);
            if (game.SteamAppId == _appId)
                foreach (var obj in game.Catalog.Objects.Where(o => o.Kind is "mission" or "quest" || o.Category == "mission"))
                    _missionTitles.TryAdd(obj.ObjectId, obj.Title);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            // Standalone maps can still show the authored mission ID without a local project catalog.
        }
        return _missionTitles;
    }
    public event Action? StatisticOrderChanged;
    private IReadOnlyDictionary<string, double>? _rarity;

    internal async Task<IReadOnlyDictionary<string, double>> GetRarityAsync()
    {
        if (_rarity is not null) return _rarity;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var result = await AchievementRarity.LoadAsync(_http, _appId, timeout.Token);
        if (result.Count > 0) _rarity = result;
        return result;
    }

    public void LoadMapContent(MapProject project)
    {
        var map = project.Document;
        _routeOverrides.RemoveAll(x => x.MapId == map.MapId);
        if (map.AchievementRoutes.TryGetValue(_appId, out var routes)) _routeOverrides.Add((map.MapId, routes));
        foreach (var guide in project.Document.AchievementGuides.Where(g => g.AppId == _appId))
            _packageGuides[guide.Id] = (guide, project);
        foreach (var row in Achievements.Concat(_missionPlaceholders.Values)) { ApplyPackageContent(row); ApplyStatistic(row); }
        AchievementsChanged?.Invoke();
    }

    private void ApplyPackageContent(SteamAchievementViewModel row)
    {
        if (!_packageGuides.TryGetValue(row.Definition.Id, out var content)) return;
        row.Guide = string.IsNullOrWhiteSpace(content.Guide.Guide) ? AchievementGuideCatalog.EmptyGuide : content.Guide.Guide;
        row.Tags = content.Guide.Tags ?? _guides.GetTags(_appId, row.Definition.Id);
        row.ScreenshotUris = [];
        row.ScreenshotAssets = content.Guide.Screenshots.Select(content.Project.GetAsset).ToArray();
        if (row.Icon is not null) return;
        var icon = content.Guide.Icon ?? content.Project.Document.Markers.FirstOrDefault(m => m.Icon is not null &&
            m.Achievement?.AppId == _appId && string.Equals(m.Achievement.Id, row.Definition.Id, StringComparison.OrdinalIgnoreCase))?.Icon;
        if (icon is not null)
        {
            try { row.Icon = LocalImages.Decode(content.Project.GetAsset(icon), thumbnailWidth: 64); }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { /* Try the Steam image below. */ }
        }
    }

    // A packaged guide can omit the icon even when the project includes its public Steam URL.
    // Only fetch missing artwork for an opened browser. Repeated route steps reuse the same live row.
    private async Task LoadCatalogIconsAsync(IReadOnlyList<SteamAchievementViewModel> rows)
    {
        if (_disposed || ReferenceEquals(rows, Achievements)) return;
        using var parallelism = new SemaphoreSlim(4);
        var tasks = new List<Task>();
        foreach (var row in rows)
        {
            if (row.Icon is not null || _loadingCatalogIcons.Contains(row)) continue;
            string? url = !string.IsNullOrEmpty(row.Definition.IconUrl) ? row.Definition.IconUrl : _guides.GetDefinition(_appId, row.Definition.Id)?.IconUrl;
            if (url is null || SteamImageUrl.ToHttps(url) is not { } uri || !uri.AbsolutePath.Contains($"/apps/{_appId}/", StringComparison.Ordinal)) continue;
            _loadingCatalogIcons.Add(row);
            tasks.Add(LoadOne(row, url));
        }
        await Task.WhenAll(tasks);

        async Task LoadOne(SteamAchievementViewModel row, string url)
        {
            try
            {
                await parallelism.WaitAsync(_lifetime.Token);
                try
                {
                    byte[]? bytes = await _images.GetAsync(url, _lifetime.Token);
                    if (!_disposed && bytes is not null && row.Icon is null && _missionPlaceholders.GetValueOrDefault(row.Definition.Id) == row)
                        row.Icon = LocalImages.Decode(bytes, thumbnailWidth: 64);
                }
                finally { parallelism.Release(); }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or ArgumentException) { }
            finally { _loadingCatalogIcons.Remove(row); }
        }
    }

    partial void OnIsSignedInChanged(bool value) => AchievementsChanged?.Invoke();

    // Browsing bundled guides should never change personal Steam totals.
    public IReadOnlyList<SteamAchievementViewModel> GetBrowserRows()
    {
        if (_disposed) return [];
        if (IsSignedIn && Achievements.Count != 0) return Achievements;
        return _packageGuides.Keys.Concat(_guides.GetAchievementIds(_appId)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => GetAchievement(id)).ToArray();
    }

    public SteamAchievementViewModel GetAchievement(string id, string? title = null, string? description = null)
    {
        // Community XML and Web API schemas may return different casing for the same API name.
        if (IsSignedIn && Achievements.FirstOrDefault(a => string.Equals(a.Definition.Id, id, StringComparison.OrdinalIgnoreCase)) is { } live) return live;
        var packaged = _packageGuides.GetValueOrDefault(id).Guide;
        var definition = _definitions.GetValueOrDefault(id) ?? (packaged is null ? null :
            new SteamAchievement(packaged.Id, packaged.Title, packaged.Description, "", "", null, null)) ?? _guides.GetDefinition(_appId, id) ??
            new SteamAchievement(id, title ?? id, description ?? "Условие Steam пока не загружено.", "", "", null, null);
        // Metadata may survive logout; personal progress must never survive it.
        string message = IsSignedIn
            ? "Статус этого достижения не получен от Steam. Обновите данные во вкладке «Достижения»."
            : SteamAchievementViewModel.SignInMessage;
        if (!_missionPlaceholders.TryGetValue(id, out var row) || row.Definition != definition || row.UnsynchronizedMessage != message)
        {
            row?.Icon?.Dispose();
            _missionPlaceholders[id] = row = CreateRow(definition with { IsUnlocked = null, UnlockedAt = null }, message);
        }
        ApplyStatistic(row);
        return row;
    }

    private SteamAchievementViewModel CreateRow(SteamAchievement definition, string? unknownMessage = null, DateTimeOffset? cachedAt = null)
    {
        var row = new SteamAchievementViewModel(definition, _guides.GetDescription(_appId, definition.Id))
        {
            Tags = _guides.GetTags(_appId, definition.Id),
            CachedAt = cachedAt,
            UnsynchronizedMessage = unknownMessage ?? "Steam не предоставил статус этого достижения. Обновите данные и проверьте доступ к игровой информации профиля.",
            ScreenshotAssets = _gameDirectory is null ? [] : _guides.GetScreenshots(_appId, definition.Id)
                .Select(p => File.ReadAllBytes(Path.Combine(_gameDirectory, p))).ToArray()
        };
        ApplyPackageContent(row);
        return row;
    }

    public void ApplyStatistics(string source, IReadOnlyDictionary<string,decimal?> statistics)
    {
        _source = source;
        _statistics = statistics;
        foreach (var row in Achievements.Concat(_missionPlaceholders.Values)) ApplyStatistic(row);
        StatisticOrderChanged?.Invoke();
    }

    private void ApplyStatistic(SteamAchievementViewModel row)
    {
        var binding = _packageGuides.TryGetValue(row.Definition.Id, out var content)
            ? content.Guide.Statistic : _guides.GetStatisticBinding(_appId, row.Definition.Id);
        var value = binding is null ? null : _statistics?.GetValueOrDefault(binding.StatisticId);
        row.ApplyStatistic(binding, value, _source);
    }

    private SteamAchievementViewModel MissionPlaceholder(string id)
    {
        return GetAchievement(id);
    }
    public System.Collections.Generic.IReadOnlyList<SteamAchievementViewModel> GetMissionAchievements(string missionId) =>
        _guides.GetAchievementsForMission(_appId, missionId)
            .Where(id => !_packageGuides.ContainsKey(id))
            .Concat(_packageGuides.Values.Where(c => c.Guide.MissionIds.Contains(missionId, StringComparer.Ordinal)).Select(c => c.Guide.Id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(MissionPlaceholder).ToArray();

    public SteamViewModel(ISteamDataProvider? provider = null, string? storageDirectory = null, HttpClient? http = null, int appId = 0, string? gameDirectory = null, string? gameId = null)
    {
        _appId = appId;
        if (appId <= 0) Status = "";
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        string directory = storageDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameStatsTracker");
        _accountPath = Path.Combine(directory, "steam-account.json");
        _provider = provider ?? new CachedSteamDataProvider(new SteamCommunityDataProvider(_http), Path.Combine(directory, "SteamCache", "community-v1"));
        _images = new(_http, Path.Combine(directory, "SteamCache", "images"));
        _gameDirectory = gameDirectory;
        if (gameDirectory is not null)
        {
            var path = Path.Combine(gameDirectory, "achievements.json");
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                _guides.Load(stream);
            }
            if (gameId is not null)
                foreach (var map in new BundledMapCatalog(gameDirectory).List(gameId)) LoadMapContent(map.Project);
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
        AccountChanged += SharedAccountChanged;
        TrackerLanguage.Changed += LanguageChanged;
    }

    private async void LanguageChanged()
    {
        _definitions.Clear();
        if (_disposed || !IsSignedIn || _steamId is null || _appId <= 0) return;
        if (IsBusy) _reloadAccount = true;
        else await InitializeAsync();
    }

    public Task InitializeAsync() => IsSignedIn ? LoadSteamAsync(false) : Task.CompletedTask;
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
        { if (!_disposed && _steamId == id) ProfileStatus = ex is SteamCommunityException ? ex.Message : "Не удалось обновить профиль или аватар. Показаны последние доступные данные."; }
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
            AccountChanged?.Invoke(this, id);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_accountPath)!);
                // Public identifier only; not a persistent Steam session or credential.
                File.WriteAllText(_accountPath, JsonSerializer.Serialize(id));
                Status = _appId > 0 ? "Вход выполнен. Загружаем профиль и достижения…" : "";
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
        AccountChanged?.Invoke(this, null);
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
    private Task RefreshAsync() => LoadSteamAsync(true);

    private async Task LoadSteamAsync(bool forceRefresh)
    {
        if (!CanRefresh()) return;
        IsBusy = true;
        if (_appId > 0) Status = "Загрузка достижений Steam…";
        string? requestedAccount = _steamId;
        try
        {
            await RefreshProfileAsync();
            if (_disposed || _appId <= 0 || requestedAccount is null || requestedAccount != _steamId) return;
            var language = TrackerLanguage.Code;
            var data = forceRefresh
                ? await _provider.RefreshAchievementsAsync(requestedAccount, _appId, _lifetime.Token)
                : await _provider.GetAchievementsAsync(requestedAccount, _appId, _lifetime.Token);
            if (_disposed || requestedAccount != _steamId || language != TrackerLanguage.Code) return;
            var result = data.Value;
            var next = new List<SteamAchievementViewModel>(result.Achievements.Count);
            try
            {
                foreach (var original in result.Achievements)
                {
                    // A failed refresh can still supply known statuses for this Steam ID and game.
                    var achievement = data.Availability == SteamDataAvailability.Available
                        ? original : original with { IsUnlocked = null, UnlockedAt = null };
                    var row = CreateRow(achievement, cachedAt: data.IsStale ? data.RetrievedAt : null);
                    next.Add(row);
                    ApplyStatistic(row);
                }
            }
            catch
            {
                foreach (var row in next) row.Icon?.Dispose();
                throw;
            }
            // Notify only once: the browser can keep its selected API name across a refresh.
            ClearAchievements(notify: false);
            foreach (var row in next)
            {
                _definitions[row.Definition.Id] = row.Definition with { IsUnlocked = null, UnlockedAt = null };
                Achievements.Add(row);
            }
            AchievementsChanged?.Invoke();
            int unlocked = 0, known = 0;
            foreach (var row in Achievements) { if (row.Definition.IsUnlocked.HasValue) known++; if (row.Definition.IsUnlocked == true) unlocked++; }
            HasOverallProgress = known == Achievements.Count && known > 0;
            OverallPercent = HasOverallProgress ? unlocked * 100d / known : 0;
            Progress = HasOverallProgress ? $"Получено {unlocked} из {Achievements.Count}" : $"Достижений: {Achievements.Count} · личный прогресс неизвестен";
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
        finally
        {
            IsBusy = false;
            if (_reloadAccount && !_disposed)
            { _reloadAccount = false; await InitializeAsync(); }
        }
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
            var icon = Bitmap.DecodeToWidth(stream, 64);
            row.Icon?.Dispose(); row.Icon = icon;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ArgumentException or InvalidDataException or IOException) { }
        finally { parallelism.Release(); }
    }

    private void ClearAchievements(bool notify = true)
    {
        foreach (var row in Achievements) row.Icon?.Dispose();
        Achievements.Clear(); Progress = "-"; HasOverallProgress = false; OverallPercent = 0;
        if (notify) AchievementsChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _lifetime.Cancel(); if (_ownsHttp) _http.Dispose(); ClearAchievements();
        AccountChanged -= SharedAccountChanged;
        TrackerLanguage.Changed -= LanguageChanged;
        Avatar?.Dispose(); Avatar = null;
        foreach (var row in _missionPlaceholders.Values) row.Icon?.Dispose();
        _missionPlaceholders.Clear();
    }
}

public partial class SteamAchievementViewModel(SteamAchievement definition, string? guide = null) : ObservableObject
{
    public const string SignInMessage = "Достижения не синхронизированы. Чтобы отслеживать достижения, войдите в ваш профиль Steam.";
    public string UnsynchronizedMessage { get; init; } = SignInMessage;
    [ObservableProperty] private bool hasStatisticProgress;
    [ObservableProperty] private double statisticPercent;
    [ObservableProperty] private string statisticCounter = "";
    [ObservableProperty] private string statisticProgress = "";
    [ObservableProperty] private string statisticSource = "";

    public void ApplyStatistic(AchievementStatisticBinding? binding, decimal? current, string source)
    {
        HasKnownProgress = binding is { Target: > 0 } && current is >= 0;
        HasStatisticProgress = binding is not null;
        StatisticSource = source;
        StatisticPercent = 0;
        StatisticProgress = "";
        if (binding is null) { StatisticCounter = ""; return; }
        if (binding.Target <= 0 || current is null or < 0)
        {
            StatisticCounter = $"—/{binding.Target:0.##}";
            StatisticProgress = $"Нет данных / {binding.Target:0.##} · прогресс неизвестен";
            return;
        }
        decimal capped = Math.Min(current.Value, binding.Target);
        decimal percent = capped / binding.Target * 100m;
        StatisticPercent = (double)percent;
        StatisticCounter = $"{capped:0.##}/{binding.Target:0.##}";
        StatisticProgress = $"{StatisticCounter} — {percent:0.##}% выполнено";
    }
    public SteamAchievement Definition { get; } = definition;
    public bool HasKnownProgress { get; private set; }
    public bool HasSteamCondition => !string.IsNullOrWhiteSpace(Definition.Description);
    public DateTimeOffset? CachedAt { get; init; }
    // Map markers and completion totals require confirmed progress, even when a card shows a saved status.
    public bool? ConfirmedUnlock => CachedAt is null ? Definition.IsUnlocked : null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGuide))]
    private string guide = string.IsNullOrWhiteSpace(guide) ? AchievementGuideCatalog.EmptyGuide : guide;
    public bool HasGuide => !string.IsNullOrWhiteSpace(Guide) && Guide != AchievementGuideCatalog.EmptyGuide;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TagLabels), nameof(TagText), nameof(HasTags), nameof(IsMissable))]
    private IReadOnlyList<string> tags = [];
    public bool HasTags => Tags.Count > 0;
    public IEnumerable<string> TagLabels => Tags.Select(AchievementTag.Label);
    public string TagText => string.Join(" · ", TagLabels);
    public bool ListCompleted => ConfirmedUnlock == true;
    public string ListSymbol => ConfirmedUnlock switch { true => "✓", false => "○", _ => "—" };
    public bool IsMissable => Tags.Contains("missable");
    public string ListStatus => Definition.IsUnlocked is null ? "Статус неизвестен" : UnlockStatus;
    [ObservableProperty] private System.Collections.Generic.IReadOnlyList<string> screenshotUris = [];
    [ObservableProperty] private System.Collections.Generic.IReadOnlyList<byte[]> screenshotAssets = [];
    [ObservableProperty] private Bitmap? icon;
    public string Color => Definition.IsUnlocked switch { true => "#75D99A", false => "#FF647C", _ => "#8F96A3" };
    public string UnlockStatus => CachedAt is { } saved && Definition.IsUnlocked.HasValue
        ? $"{StatusText} · по данным Steam от {saved.ToLocalTime():dd.MM.yyyy HH:mm:ss}"
        : StatusText;
    private string StatusText => Definition.IsUnlocked switch
    {
        true => Definition.UnlockedAt is { } time ? $"Получено {time.ToLocalTime():dd.MM.yyyy HH:mm:ss}" : "Получено · Steam не указал время",
        false => "Не получено",
        null => UnsynchronizedMessage
    };
}
