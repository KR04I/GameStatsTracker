using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GameStatsTracker.Desktop;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Packages;

internal static class AgreementChecks
{
    public static void Run(Action<bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("gst-welcome-");
        try
        {
            var state = new AgreementState(directory.FullName);
            var (channel, label) = AppInfo.Version switch
            {
                var version when version.EndsWith("-dev") => (PackageChannel.Development, "DEVELOPMENT"),
                var version when version.Contains("-beta.") => (PackageChannel.ClosedBeta, "CLOSED BETA"),
                _ => (PackageChannel.Stable, "")
            };
            check(AppInfo.Channel == channel && state.ShouldShowWelcome == (channel != PackageChannel.Development),
                "Only distributed builds require the welcome screen on first launch");
            var main = new MainWindow();
            main.Show();
            bool marked = channel != PackageChannel.Stable;
            check(main.Title == (marked ? $"GameStatsTracker — {label} · {AppInfo.Version}" : $"GameStatsTracker {AppInfo.Version}") &&
                main.FindControl<Border>("BuildMark")!.IsVisible == marked &&
                main.FindControl<TextBlock>("BuildChannel")!.Text == label,
                "Title and sidebar identify development and beta builds; release has no watermark");
            var versionText = main.FindControl<TextBlock>("PublicVersion")!;
            check(versionText.IsVisible == !marked && versionText.Text == AppInfo.Version &&
                (marked || (AppInfo.ReleaseRevision is >= 1 and <= 65534 && AppInfo.BuildLabel == AppInfo.Version)),
                "Public version label omits channel, revision and commit");
            main.Close();
            int openings = 0;
            InformationWindow Welcome()
            {
                var window = new InformationWindow(state, () => openings++);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                return window;
            }
            static void Click(Window window, string name) => window.FindControl<Button>(name)!
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var first = Welcome();
            Click(first, "Dismiss");
            check(!first.IsVisible && !state.IsAccepted && openings == 0 && !directory.EnumerateFiles().Any(),
                "Declining the welcome screen neither opens the library nor records consent");

            var second = Welcome();
            string expectedVersion = marked ? $"{label}  ·  {AppInfo.BuildLabel}" : AppInfo.Version;
            check(second.FindControl<TextBlock>("BuildInfo")!.Text == expectedVersion &&
                (marked || second.FindControl<TextBlock>("LocalNote")!.Text?.Contains("тест") == false),
                "Welcome screen shows the public version without test instructions");
            var documents = second.FindControl<ComboBox>("Documents")!;
            var paragraphs = second.FindControl<StackPanel>("Paragraphs")!;
            string Text() => string.Join("\n", paragraphs.Children.OfType<SelectableTextBlock>().Select(t => t.Text));
            check(Text().Contains("Пользовательское соглашение") &&
                Text().Contains("Условия закрытого тестирования") == AppInfo.IsBeta,
                "Welcome text is present and specific to this distribution channel");
            bool hasMit = false;
            for (int index = 0; index < documents.ItemCount; index++)
            {
                documents.SelectedIndex = index;
                var text = Text();
                check(!string.IsNullOrWhiteSpace(text), "Document is readable offline: " + documents.SelectedItem);
                if (!marked) check(!text.Contains("ClosedBeta", StringComparison.OrdinalIgnoreCase) &&
                    !text.Contains("тестовая версия", StringComparison.OrdinalIgnoreCase) && !text.Contains("беты", StringComparison.OrdinalIgnoreCase),
                    "Public document has no beta labels: " + documents.SelectedItem);
                hasMit |= text.Contains("Permission is hereby granted") && text.StartsWith("MIT License");
            }
            check(hasMit != AppInfo.IsBeta, "Public distribution shows the original MIT license");
            Click(second, "Accept");
            check(!second.IsVisible && openings == 1 && new AgreementState(directory.FullName).IsAccepted && !state.ShouldShowWelcome,
                "Only acceptance opens the library and persists across launches");
            File.WriteAllText(directory.EnumerateFiles().Single().FullName, "older revision");
            check(!state.IsAccepted, "An old agreement does not suppress the current welcome screen");

            var about = new InformationWindow();
            about.Show();
            check(about.FindControl<TextBlock>("BuildInfo")!.Text == expectedVersion,
                "About displays just the public version on stable builds");
            Click(about, "Dismiss");
            check(!state.IsAccepted && openings == 1, "Reading About never accepts a new agreement");
        }
        finally { directory.Delete(true); }
    }
}
