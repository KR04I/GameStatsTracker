using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.ViewModels;

public sealed partial class GameFoldersViewModel : ObservableObject
{
    private readonly GameFolderLocator _locator;
    private readonly Func<GameFoldersViewModel, Task> _reload;
    [ObservableProperty] private string? installation;
    [ObservableProperty] private string? saves;
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool expanded;
    public string Summary { get; }
    public string InstallationHint => "Внутри папки должен быть файл " + _locator.Executable;
    public string SavesHint => _locator.SavesHint + ". Оставьте поле пустым для автопоиска.";

    public GameFoldersViewModel(GameFolderLocator locator, GameFolders found, Func<GameFoldersViewModel, Task> reload)
    {
        _locator = locator;
        _reload = reload;
        installation = found.Installation;
        saves = found.Saves;
        expanded = installation is null || saves is null;
        Summary = (installation, saves) switch
        {
            (null, null) => "Игра и сохранения не найдены. Укажите папки вручную.",
            (null, _) => "Сохранения найдены. Укажите корневую папку игры.",
            (_, null) => "Игра найдена. Укажите папку сохранений, если уже сохранялись.",
            _ => "Папки игры и сохранений · посмотреть или изменить"
        };
    }

    [RelayCommand] private Task ApplyAsync() => UpdateAsync(false);
    [RelayCommand] private Task ResetAsync() => UpdateAsync(true);

    private async Task UpdateAsync(bool reset)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = null;
        var selection = new GameFolders(Installation, Saves);
        try
        {
            await Task.Run(() =>
            {
                if (reset) _locator.Reset();
                else _locator.Save(selection);
            });
        }
        catch (Exception ex) when (ex is InvalidDataException || GameFolderLocator.PathError(ex))
        {
            Error = ex.Message;
            return;
        }
        finally { IsBusy = false; }
        await _reload(this);
    }
}
