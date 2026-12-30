using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace GameStatsTracker.Desktop.Views;

public partial class InformationWindow : Window
{
    private const string Branding = "Подлинность и имя проекта";
    private readonly AgreementState? _agreement;
    private readonly Action? _continue;

    public InformationWindow() : this(null, null) { }

    public InformationWindow(AgreementState? agreement, Action? onAccepted)
    {
        InitializeComponent();
        _agreement = agreement;
        _continue = onAccepted;
        bool welcome = agreement is not null;
        if (welcome)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Title = "Пользовательское соглашение — GameStatsTracker";
            Heading.Text = "Добро пожаловать в GameStatsTracker";
            Dismiss.Content = "Выйти из приложения";
            if (!AppInfo.IsBeta)
            {
                Accept.Content = "Продолжить";
                LocalNote.Text = "Отметка об ознакомлении сохраняется только на этом компьютере.";
            }
        }
        LocalNote.IsVisible = Accept.IsVisible = welcome;
        Links.IsVisible = !welcome;
        BuildInfo.Text = AppInfo.VersionLabel;
        if (!AppInfo.ShowBuildMark) BuildInfo.Foreground = Brushes.Gainsboro;
        if (AppInfo.IsDevelopment) BuildInfo.Foreground = Brushes.LightSkyBlue;
        Credits.Text = AppInfo.Copyright + (AppInfo.IsBeta ? "  ·  Лицензия публичного релиза: MIT" : "  ·  Лицензия: MIT");

        var documents = new Dictionary<string, Func<string>>
        {
            [AppInfo.IsBeta ? "Условия тестирования и соглашение" : "Пользовательское соглашение"] = () => AppInfo.Agreement,
            ["Конфиденциальность"] = () => AppInfo.Document("PRIVACY.md"),
            [Branding] = () => AppInfo.Document("BRANDING.md"),
            ["Сторонние компоненты"] = () => AppInfo.Document("THIRD-PARTY-NOTICES.md")
        };
        if (!AppInfo.IsBeta) documents.Add("Лицензия MIT", () => AppInfo.Document("LICENSE"));
        Documents.ItemsSource = documents.Keys.ToArray();
        Documents.SelectionChanged += (_, _) =>
        {
            if (Documents.SelectedItem is string name) ShowDocument(documents[name]());
        };
        Documents.SelectedIndex = 0;
    }

    private void ShowDocument(string text)
    {
        Paragraphs.Children.Clear();
        foreach (string paragraph in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            bool heading = paragraph.StartsWith('#');
            Paragraphs.Children.Add(new SelectableTextBlock
            {
                Tag = "OriginalText", Text = paragraph.TrimStart('#', ' '), TextWrapping = TextWrapping.Wrap,
                FontSize = heading ? 17 : 14, FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = heading ? Brushes.White : Brushes.Gainsboro
            });
        }
        Reader.Offset = default;
    }

    private void DismissClick(object? sender, RoutedEventArgs e) => Close();

    private void AcceptClick(object? sender, RoutedEventArgs e)
    {
        if (_agreement is null || _continue is null) return;
        try { _agreement.Accept(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("Не удалось сохранить отметку. Проверьте права на папку данных и повторите попытку. " + ex.Message);
            return;
        }
        _continue();
        Close();
    }

    private void ProjectClick(object? sender, RoutedEventArgs e) => OpenPage("");
    private void ReleasesClick(object? sender, RoutedEventArgs e) => OpenPage("/releases");
    private void VerifyClick(object? sender, RoutedEventArgs e) => Documents.SelectedItem = Branding;
    private void IssuesClick(object? sender, RoutedEventArgs e)
    {
        if (AppInfo.IsBeta)
            ShowMessage($"Сообщите об ошибке через канал приглашения на тест. Укажите сборку {AppInfo.BuildLabel} и шаги воспроизведения. Удалите из отчёта личные данные.");
        else OpenPage("/issues");
    }

    private void OpenPage(string path)
    {
        string url = AppInfo.ProjectUrl + path;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        { ShowMessage("Не удалось открыть браузер. Адрес: " + url); }
    }

    private void ShowMessage(string message)
    {
        Message.Text = message;
        Message.IsVisible = true;
    }
}
