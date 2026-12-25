using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Packages;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private readonly GameStore _store;
    private DistributionCatalog _catalog = new(1, []);
    private ModuleSession? _session;
    private CancellationTokenSource? _operation;
    private bool _opening;
    private bool _disposed;
    private readonly CancellationTokenSource _lifetime = new();
    [ObservableProperty] private bool isGamesPage = true;
    [ObservableProperty] private bool isGameDetailsPage;
    [ObservableProperty] private bool isLogsPage;
    [ObservableProperty] private Control? gameContent;
    [ObservableProperty] private GameFoldersViewModel? gameFolders;
    [ObservableProperty] private Views.ObjectBrowser? browser;
    [ObservableProperty] private SteamViewModel? steam;
    [ObservableProperty] private bool hasSteam;
    [ObservableProperty] private string completion = "";
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string logsText = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int percent;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateTitle))] private DesktopRelease? desktopUpdate;
    public string UpdateTitle => DesktopUpdate is not { } release ? "" : release.Version == AppInfo.ReleaseVersion
        ? $"Доступно обновление для {AppInfo.Version}" : $"Доступна версия v{release.Version}";
    [ObservableProperty] private string updateError = "";
    [ObservableProperty] private bool needsGitHubAccess;
    public string? GitHubRepository => _store.GitHubRepository;

    public async Task ConnectGitHubAsync(string access)
    {
        if (_disposed || IsBusy || !NeedsGitHubAccess) return;
        _store.SetGitHubAccess(access.Trim());
        await Refresh();
    }
    public ObservableCollection<GameItemViewModel> Games { get; } = [];
    public ObservableCollection<ProgressBarModel> Goals { get; } = [];

    public string CatalogSource => !_store.HasFeed ? "Каталог не подключён · установите трекер из файла .gstgame" :
        GitHubRepository is { } repo ? "Источник трекеров: GitHub · " + repo :
        _store.IsLocalFeed ? "Источник трекеров: локальная папка" : "Источник трекеров: онлайн-каталог";

    public MainWindowViewModel() : this(GameStore.Default(Http, AppInfo.Channel)) { }
    public MainWindowViewModel(GameStore store)
    {
        _store = store;
        try { _catalog = _store.Cached(); }
        catch (Exception e) { AppendLog(e.Message); }
        if (AppInfo.IsInstalled)
        {
            try { File.Delete(Path.Combine(_store.Root, "Updates", DesktopRelease.FileName(AppInfo.ReleaseVersion))); }
            catch (IOException) { /* Setup may still be exiting. */ }
            catch (UnauthorizedAccessException) { }
        }
        Reload();
    }
    public async Task InitializeAsync()
    {
        // Cached cards and installed trackers remain usable during a slow or unavailable feed request.
        if (!_store.HasFeed) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var updated = await RefreshReleases(timeout.Token);
            if (_disposed || IsBusy) return;
            _catalog = updated;
            Reload();
            foreach (var release in updated.Games)
            {
                if (_disposed || IsBusy || timeout.IsCancellationRequested) return;
                try
                {
                    var path = await _store.CoverAsync(release, timeout.Token);
                    if (!_disposed && path is not null && release.CoverHash is { } hash) Games.FirstOrDefault(g => g.Id == release.GameId)?.SetCover(path, hash);
                }
                catch (Exception e) { AppendLog(e.Message); }
            }
        }
        catch (Exception e)
        {
            if (!_disposed && !IsBusy) { AppendLog(e.Message); Status = "Локальная библиотека · " + e.Message; }
        }
    }

    private async Task<DistributionCatalog> RefreshReleases(CancellationToken token)
    {
        // A newer game catalog format must not prevent older clients from finding a Desktop update.
        DistributionCatalog catalog;
        try
        {
            catalog = await _store.RefreshAsync(token);
            NeedsGitHubAccess = false;
        }
        catch (GitHubAccessException) { RequireGitHubAccess(); throw; }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            if (AppInfo.IsInstalled && !_disposed) await CheckDesktopUpdate(token);
            throw;
        }
        if (AppInfo.IsInstalled && !_disposed) await CheckDesktopUpdate(token);
        return catalog;
    }

    private void RequireGitHubAccess()
    {
        _store.SetGitHubAccess(null);
        NeedsGitHubAccess = true;
        DesktopUpdate = null;
        UpdateError = "";
    }

    private async Task CheckDesktopUpdate(CancellationToken token)
    {
        try
        {
            DesktopUpdate = await _store.FindUpdateAsync(AppInfo.Channel, AppInfo.ReleaseVersion, token, AppInfo.ReleaseRevision);
            UpdateError = "";
        }
        catch (Exception e) when (!_disposed)
        {
            // A timeout of the optional update check must not discard a valid game catalog.
            if (_operation?.IsCancellationRequested == true) throw;
            if (e is GitHubAccessException) RequireGitHubAccess();
            DesktopUpdate = null;
            UpdateError = "Не удалось проверить обновление приложения. Повторите через «Обновить каталог».";
            AppendLog(e.Message);
        }
    }

    [RelayCommand] private Task UpdateDesktop() => Run("Загрузка обновления приложения…", async token =>
    {
        if (!AppInfo.IsInstalled || DesktopUpdate is not { } release ||
            Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        var progress = new Progress<int>(p => { if (_operation?.Token == token) Percent = p; });
        string path = await Task.Run(() => _store.DownloadUpdateAsync(release, AppInfo.Channel, AppInfo.ReleaseVersion, progress, token, AppInfo.ReleaseRevision), token);
        token.ThrowIfCancellationRequested();
        var start = UpdateInstaller(path, AppContext.BaseDirectory);
        using var setup = Process.Start(start) ?? throw new IOException("Не удалось запустить установщик.");
        desktop.Shutdown();
    });

    internal static ProcessStartInfo UpdateInstaller(string path, string installDirectory) => new(path)
    {
        UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)!,
        ArgumentList = { "/SP-", "/SILENT", "/NORESTART", "/GSTUPDATE=1", "/DIR=" + Path.TrimEndingDirectorySeparator(installDirectory) }
    };

    private void Reload()
    {
        foreach (var card in Games) card.ImageSource?.Dispose();
        Games.Clear();
        var installed = _store.Installed(AppendLog).ToDictionary(g => g.Project.GameId);
        foreach (var release in _catalog.Games)
        {
            installed.Remove(release.GameId, out var game);
            Games.Add(new(this, release, game, Path.Combine(_store.Root, "Catalog", release.CoverName)));
        }
        foreach (var game in installed.Values) Games.Add(new(this, null, game, null));
        int available = Games.Count;
        foreach (var entry in _store.InDevelopment.Values) Games.Add(new(entry));
        Status = available == 0 ? (_store.HasFeed ? "В каталоге пока нет доступных трекеров." : "") : $"Установлено: {Games.Count(c => c.IsInstalled)} из {available}";
    }

    private async Task Run(string message, Func<CancellationToken,Task> action)
    {
        if (_disposed || IsBusy) return;
        ShowGames();
        using var operation = new CancellationTokenSource();
        _operation = operation;
        IsBusy = true; Percent = 0; Status = message;
        try
        {
            await action(operation.Token);
            if (!_disposed) Reload();
        }
        catch (OperationCanceledException) { Status = operation.IsCancellationRequested ? "Операция отменена." : "Время ожидания истекло."; }
        catch (GitHubAccessException e) { RequireGitHubAccess(); Status = e.Message; AppendLog(e.Message); }
        catch (Exception e) { Status = e.GetBaseException().Message; AppendLog(e.ToString()); }
        finally { _operation = null; IsBusy = false; }
    }

    [RelayCommand] private void Cancel() => _operation?.Cancel();
    [RelayCommand] private Task Refresh() => Run("Обновление каталога…", async token =>
    {
        var catalog = await RefreshReleases(token);
        foreach (var release in catalog.Games)
        {
            try { await _store.CoverAsync(release, token); }
            catch (Exception e) when (!token.IsCancellationRequested) { AppendLog(e.Message); }
        }
        _catalog = catalog;
    });

    public Task ImportAsync(string path) => Run("Проверка пакета…", token => Task.Run(() => _store.Install(path, token), token));
    internal Task Install(GameRelease release) => Run((_store.IsLocalFeed ? "Установка из папки: " : "Загрузка: ") + release.Title, token =>
    {
        var progress = new Progress<int>(p => { if (_operation?.Token == token) Percent = p; });
        return Task.Run(() => _store.InstallAsync(release, progress, token), token);
    });
    internal Task Remove(string id) => Run("Удаление трекера…", token => Task.Run(() => _store.Remove(id), token));

    internal async Task OpenAsync(string id)
    {
        if (_disposed || IsBusy) return;
        ShowGames();
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _operation = operation;
        _opening = true;
        IsBusy = true;
        Percent = 0;
        string previousStatus = Status;
        Status = "Поиск игры и сохранений…";
        string? version = null;
        ModuleSession? pending = null;
        try
        {
            var game = _store.Read(id);
            version = game.Project.Version;
            game.Manifest.Validate(game.Directory);
            var context = new GameContext(game.Project, game.Directory, _store.UserDirectory(id), new(), ShowGames, AppendLog);
            pending = new(game);
            if (pending.Module is IGameFolderProvider provider)
            {
                var locator = new GameFolderLocator(provider.FolderProfile, game.Project.SteamAppId, context.UserDataDirectory);
                GameFolders found;
                try { found = await Task.Run(() => locator.Find(operation.Token), operation.Token); }
                catch (Exception ex) when (GameFolderLocator.PathError(ex))
                {
                    AppendLog("Автопоиск: " + ex.Message);
                    found = new(null, null);
                }
                operation.Token.ThrowIfCancellationRequested();
                context = context with { Folders = found };
                GameFolders = new(locator, found, async editor =>
                {
                    if (ReferenceEquals(GameFolders, editor)) await OpenAsync(id);
                });
            }
            pending.Start(context);
            _session = pending;
            pending = null;
            context.States.Changed += Changed;
            Steam = _session.Module.Steam;
            Steam.AchievementsChanged += SteamChanged;
            HasSteam = game.Project.SteamAppId is not null;
            GameContent = _session.Module.Page;
            if (game.Project.Runtime is not null || game.Project.Relationships.Length > 0)
                Browser = new Views.ObjectBrowser(game.Project, Steam);
            IsGamesPage = false; IsGameDetailsPage = true;
            SteamChanged();
            Status = previousStatus;
            AppendLog("Открыта игра: " + game.Project.Title);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            Status = "Поиск отменён.";
            return;
        }
        catch (Exception e)
        {
            ShowGames();
            AppendLog(e.ToString());
            string error = e.GetBaseException().Message;
            try
            {
                if (version is not null && _store.FinishActivation(id, version, false))
                {
                    Reload();
                    error = "Восстановлена предыдущая версия. Ошибка обновления: " + error;
                }
            }
            catch (Exception rollback) { AppendLog(rollback.ToString()); error += " · " + rollback.Message; }
            Status = error;
            return;
        }
        finally
        {
            _opening = false;
            _operation = null;
            IsBusy = false;
            pending?.Dispose();
        }
        try { _store.FinishActivation(id, version, true); }
        catch (Exception e) { AppendLog(e.Message); }
    }

    private readonly Dictionary<string, bool?> _unlocks = new(StringComparer.OrdinalIgnoreCase);
    private void SteamChanged()
    {
        _unlocks.Clear();
        if (Steam is { IsSignedIn: true } && Steam.AppId == _session?.Context.Project.SteamAppId)
            foreach (var row in Steam.Achievements) _unlocks[row.Definition.Id] = row.Definition.IsUnlocked;
        if (_session is { } session) Changed(session.Context.States.Get(session.Context.Project.GameId));
    }

    private void Changed(GameStateSnapshot? snapshot)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Changed(snapshot)); return; }
        if (_session is null) return;
        var p = _session.Context.Project;
        if (!ReferenceEquals(snapshot, _session.Context.States.Get(p.GameId))) return;
        Browser?.Update(snapshot, _unlocks);
        var goals = p.Completion.SelectMany(profile => p.Evaluate(profile, snapshot, _unlocks)
            .Select(group => new ProgressBarModel(profile.Title, group))).ToArray();
        for (int i = 0; i < goals.Length; i++)
        {
            if (i == Goals.Count) Goals.Add(goals[i]);
            else if (Goals[i] != goals[i]) Goals[i] = goals[i];
        }
        Completion = string.Join("\n", goals.Select(g => g.Caption));
    }

    [RelayCommand] private void ShowGames()
    {
        if (_opening) _operation?.Cancel();
        if (Steam is not null) Steam.AchievementsChanged -= SteamChanged;
        _unlocks.Clear();
        Goals.Clear(); Completion = "";
        Browser = null; GameContent = null; GameFolders = null; Steam = null; HasSteam = false;
        if (_session is not null)
        {
            _session.Context.States.Changed -= Changed;
            try { _session.Dispose(); }
            catch (Exception ex) { AppendLog(ex.ToString()); }
            finally { _session = null; }
        }
        IsGameDetailsPage = IsLogsPage = false; IsGamesPage = true;
    }
    [RelayCommand] private void ShowLogs() { ShowGames(); IsGamesPage = false; IsLogsPage = true; }
    [RelayCommand] private void ShowAchievements() => _session?.Module.ShowAchievements();
    [RelayCommand] private void ClearLogs() => LogsText = "";
    private void AppendLog(string message) => LogsText += $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}";
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _lifetime.Cancel(); _lifetime.Dispose(); Cancel(); ShowGames();
        _store.SetGitHubAccess(null);
        foreach (var card in Games) card.ImageSource?.Dispose();
    }
}

public sealed record ProgressBarModel(string Profile, GroupProgress Goal)
{
    public double Percent => Goal.Completed * 100.0 / Goal.Required;
    public string Caption => $"{Profile} · {Goal.Title}: {Goal.Completed}/{Goal.Required}" +
        (Goal.Completed == Goal.Required ? " · 100%" : Goal.Unknown > 0 ? $" · нет данных: {Goal.Unknown}" : $" · {Math.Floor(Percent)}%");
}

public sealed class GameItemViewModel : ObservableObject
{
    public GameItemViewModel(ReleaseEntry announcement)
    {
        Id = announcement.GameId;
        Title = announcement.Title;
        Edition = announcement.Edition;
        IsInDevelopment = true;
        Description = "Трекер пока недоступен для установки.";
        InstallCommand = OpenCommand = RemoveCommand = new RelayCommand(() => { }, () => false);
    }

    public GameItemViewModel(MainWindowViewModel owner, GameRelease? release, InstalledGame? installed, string? cache)
    {
        var p = installed?.Project;
        Id = release?.GameId ?? p!.GameId;
        Title = release?.Title ?? p!.Title;
        Edition = release?.Edition ?? p!.Edition;
        IsInstalled = installed is not null;
        HasUpdate = p is not null && release is not null && Version.Parse(p.Version) < Version.Parse(release.Version);
        Description = p is null ? $"Не установлен · {release!.Size / 1048576.0:F1} МБ" :
            $"Установлено · {p.Version}" + (HasUpdate ? " → " + release!.Version : "");
        var cover = installed is null ? cache : Path.Combine(installed.Directory, "cover.jpg");
        var hash = installed is null ? release?.CoverHash : installed.Manifest.Files.GetValueOrDefault("cover.jpg");
        if (hash is not null && File.Exists(cover)) SetCover(cover, hash);
        InstallCommand = new AsyncRelayCommand(() => owner.Install(release!), () => release is not null);
        OpenCommand = IsInstalled ? new AsyncRelayCommand(() => owner.OpenAsync(Id)) : InstallCommand;
        RemoveCommand = new AsyncRelayCommand(() => owner.Remove(Id));
    }
    public string Id { get; }
    public string Title { get; }
    public string Edition { get; }
    public string Description { get; }
    public bool IsInstalled { get; }
    public bool IsInDevelopment { get; }
    public bool HasUpdate { get; }
    public string ActionLabel => IsInstalled ? "Открыть" : "Установить";
    public Bitmap? ImageSource { get; private set; }
    public void SetCover(string path, string expectedHash)
    {
        if (ImageSource is not null) return;
        try
        {
            using var image = File.OpenRead(path);
            if (image.Length > 2_097_152 || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image)) != expectedHash) return;
            image.Position = 0;
            ImageSource = new Bitmap(image);
            OnPropertyChanged(nameof(ImageSource));
        }
        catch (Exception) { /* Invalid thumbnail: leave the card usable. */ }
    }
    public ICommand OpenCommand { get; }
    public ICommand InstallCommand { get; }
    public ICommand RemoveCommand { get; }
}
