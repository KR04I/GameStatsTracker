using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GameStatsTracker.Desktop.ViewModels;
using System;
using System.Linq;
using System.Threading.Tasks;
using GameStatsTracker.Core;
using GameStatsTracker.Desktop.Localization;

namespace GameStatsTracker.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        if (AppInfo.IsDevelopment) BuildChannel.Foreground = Brushes.LightSkyBlue;
        Opened += async (_, _) => { if (DataContext is MainWindowViewModel vm) await vm.InitializeAsync(); };
        Closed += (_, _) => (DataContext as IDisposable)?.Dispose();
    }
    private async void AboutClick(object? sender, RoutedEventArgs e) => await new InformationWindow().ShowDialog(this);
    private async void SettingsClick(object? sender, RoutedEventArgs e) => await new LanguageSettingsWindow().ShowDialog(this);

    private async void GitHubAccessClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { GitHubRepository: { } repo } vm || !vm.NeedsGitHubAccess) return;
        var dialog = new Window { Title = "Доступ к закрытому репозиторию", Width = 530, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant };
        var access = new TextBox { PasswordChar = '●', PlaceholderText = "github_pat_…", MaxLength = 256, IsUndoEnabled = false };
        var open = new Button { Content = "Создать токен на GitHub" };
        var ok = new Button { Content = "Подключить", IsDefault = true };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        var error = new TextBlock { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        open.Click += (_, _) =>
        {
            var url = $"https://github.com/settings/personal-access-tokens/new?name=GameStatsTracker&target_name={repo.Split('/')[0]}&contents=read&expires_in=7";
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception) { error.Text = "Откройте в браузере github.com/settings/personal-access-tokens/new"; error.IsVisible = true; }
        };
        ok.Click += (_, _) =>
        {
            if (access.Text?.Trim().StartsWith("github_pat_", StringComparison.Ordinal) == true) dialog.Close(true);
            else { error.Text = "Укажите Fine-grained personal access token."; error.IsVisible = true; }
        };
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(22), Spacing = 14, Children =
        {
            new TextBlock { Text = $"Только для владельца приватной беты. На GitHub выберите Only select repositories → {repo}, затем Contents → Read-only. Вставьте свой временный токен в поле ниже.", TextWrapping = TextWrapping.Wrap },
            open, access, error,
            new TextBlock { Text = "Доступ нужен только для закрытого репозитория. Токен используется до закрытия программы и не записывается на диск.", TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { cancel, ok } }
        } };
        bool accepted = await dialog.ShowDialog<bool>(this);
        var value = access.Text;
        access.Text = null;
        if (accepted && value is not null)
        {
            try { await vm.ConnectGitHubAsync(value); }
            catch (ArgumentException ex) { vm.Status = ex.Message; }
        }
    }

    private async void BrowseGameClick(object? sender, RoutedEventArgs e) => await BrowseAsync(sender, false);
    private async void BrowseSavesClick(object? sender, RoutedEventArgs e) => await BrowseAsync(sender, true);

    private async Task BrowseAsync(object? sender, bool saves)
    {
        if (sender is not Button { DataContext: GameFoldersViewModel vm }) return;
        try
        {
            var selected = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = TrackerLanguage.Text(saves ? "Выберите папку сохранений" : "Выберите корневую папку игры"), AllowMultiple = false
            });
            if (selected.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            vm.Error = null;
            if (saves) vm.Saves = path;
            else vm.Installation = path;
        }
        catch (Exception ex) { vm.Error = "Не удалось выбрать папку. Введите путь вручную. " + ex.Message; }
    }

    private async void RemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameItemViewModel game }) return;
        var dialog = new Window { Title = "Удаление трекера", Width = 430, Height = 210, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var ok = new Button { Content = "Удалить" };
        var cancel = new Button { Content = "Отмена" };
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Spacing = 18, Margin = new Avalonia.Thickness(24), Children =
        {
            new TextBlock { Text = $"Удалить трекер {game.Title}? Настройки и ручные отметки сохранятся.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, ok } }
        } };
        if (await dialog.ShowDialog<bool>(this)) game.RemoveCommand.Execute(null);
    }
    private async void ImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = TrackerLanguage.Text("Установить трекер"), FileTypeFilter = [new FilePickerFileType("GST") { Patterns = ["*.gstgame"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await vm.ImportAsync(path);
    }
}
