using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStatsTracker.Core;

namespace GameStatsTracker.Desktop.Localization;

internal sealed class LanguageSettingsWindow : Window
{
    public LanguageSettingsWindow()
    {
        Title = "Настройки";
        Width = 510;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        var theme = new ComboBox { Name = "ThemePicker", HorizontalAlignment = HorizontalAlignment.Stretch,
            Items = { new ComboBoxItem { Content = "Тёмная" }, new ComboBoxItem { Content = "Светлая" } },
            SelectedIndex = ThemeSettings.Light ? 1 : 0 };
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var picker = new ComboBox { Name = "LanguagePicker", ItemsSource = Languages.Options,
            SelectedItem = Languages.Options.Single(x => x.Code == TrackerLanguage.Code), HorizontalAlignment = HorizontalAlignment.Stretch };
        var apply = new Button { Name = "ApplyLanguage", Content = "Применить", IsDefault = true };
        var close = new Button { Content = "Закрыть" };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "warning" } };
        var progress = new ProgressBar { Height = 4, IsIndeterminate = true };
        var retry = new Button { Content = "Повторить загрузку" };
        void Update()
        {
            bool download = picker.SelectedItem is Languages.Language { Model: not null };
            hint.Text = download
                ? "Интерфейс переключится сразу. Для перевода новых текстов GST один раз загрузит модель с Hugging Face (109 МиБ). Перевод выполняется на компьютере. Названия и условия достижений GST запрашивает у Steam по ID игры."
                : "Русский — исходный язык руководств и маршрутов. Загрузка модели не требуется.";
            progress.IsVisible = download && Languages.Loading;
            retry.IsVisible = download && Languages.Failed;
            status.Text = !download ? "" : Languages.Loading ? "Подготовка перевода… Окно можно закрыть." : Languages.Failed ?
                "Модель недоступна. Для текстов без перевода показан оригинал." : TrackerLanguage.Code == "ru" ? "" : "Автоперевод доступен без сети.";
            status.IsVisible = !string.IsNullOrEmpty(status.Text);
        }
        apply.Click += (_, _) =>
        {
            if (picker.SelectedItem is not Languages.Language choice) return;
            try
            {
                if (choice.Code != TrackerLanguage.Code) Languages.Select(choice);
                ThemeSettings.Select(theme.SelectedIndex == 1);
                Update();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { status.Text = "Не удалось сохранить настройки. Проверьте доступ к папке данных."; status.IsVisible = true; }
        };
        close.Click += (_, _) => Close();
        retry.Click += (_, _) => Languages.Retry();
        picker.SelectionChanged += (_, _) => Update();
        picker.AttachedToVisualTree += (_, _) => Languages.StateChanged += Update;
        picker.DetachedFromVisualTree += (_, _) => Languages.StateChanged -= Update;
        Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(24), Spacing = 14, Children =
        {
            new TextBlock { Text = "Настройки", FontSize = 22, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "Тема", FontWeight = FontWeight.SemiBold }, theme,
            new TextBlock { Text = "Язык", FontWeight = FontWeight.SemiBold },
            picker, hint, progress, status, retry,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right,
                Children = { close, apply } }
        } } };
        Update();
    }
}
