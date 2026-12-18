using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using GameStatsTracker.Games.BioShock;

namespace GameStatsTracker.DevTools;

public sealed class BioShockDiagnosticsWindow : Window
{
    private readonly TextBox _output = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Button _inspect = new() { Content = "Проверить EXE…" };
    private readonly Button _save = new() { Content = "Исследовать сохранение .bsb…" };
    private bool _closed;

    public BioShockDiagnosticsWindow()
    {
        Title = "DevTools · BioShock: Legacy Edition"; Width = 900; Height = 620;
        var latest = new Button { Content = "Найти последнее сохранение" };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { latest, _save, _inspect } };
        var grid = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,Auto,*"), RowSpacing = 16 };
        grid.Children.Add(new TextBlock { Text = "Только чтение. Проверка EXE не означает поддержку его памяти. Файлы игры и сохранения не изменяются.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        Grid.SetRow(panel, 1); grid.Children.Add(panel); Grid.SetRow(_output, 2); grid.Children.Add(_output); Content = grid;
        latest.Click += (_, _) => Run(() =>
        {
            var save = BioShockDiagnostics.ReadLatestSave();
            return save is null ? "Сохранения не найдены: " + BioShockGame.SaveDirectory
                : $"{save.Path}\n{save.Metadata.Caption}\nУровень: {save.Metadata.LevelTitle}\nРазмер: {save.Length}\nИзменено: {save.LastWriteTimeUtc:O}\nПредметы, деньги и ADAM: источник пока не подтверждён.";
        });
        _inspect.Click += async (_, _) => await PickAsync(true);
        _save.Click += async (_, _) => await PickAsync(false);
        Closed += (_, _) => _closed = true;
    }

    private async Task PickAsync(bool executable)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = executable ? "BioshockHD.exe" : "Сохранение BioShock",
            AllowMultiple = false,
            FileTypeFilter = [new(executable ? "EXE" : "BSB") { Patterns = [executable ? "*.exe" : "*.bsb"] }]
        });
        if (_closed || files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        _inspect.IsEnabled = _save.IsEnabled = false;
        try
        {
            string result = await Task.Run(() => executable ? BioShockDiagnostics.InspectExecutable(path)
                : BioShockSaveAnalyzer.ReadFile(path).ToString());
            if (!_closed) _output.Text = result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { if (!_closed) _output.Text = ex.Message; }
        finally { if (!_closed) _inspect.IsEnabled = _save.IsEnabled = true; }
    }

    private void Run(Func<string> action)
    {
        try { _output.Text = action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _output.Text = ex.Message; }
    }
}
