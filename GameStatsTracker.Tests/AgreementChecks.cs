using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GameStatsTracker.Desktop;
using GameStatsTracker.Desktop.Views;

internal static class AgreementChecks
{
    public static void Run(Action<bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("gst-welcome-");
        try
        {
            var state = new AgreementState(directory.FullName);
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
                hasMit |= text.Contains("Permission is hereby granted") && text.StartsWith("MIT License");
            }
            check(hasMit != AppInfo.IsBeta, "Public distribution shows the original MIT license");
            Click(second, "Accept");
            check(!second.IsVisible && openings == 1 && new AgreementState(directory.FullName).IsAccepted,
                "Only acceptance opens the library and persists across launches");
            File.WriteAllText(directory.EnumerateFiles().Single().FullName, "older revision");
            check(!state.IsAccepted, "An old agreement does not suppress the current welcome screen");

            var about = new InformationWindow();
            about.Show();
            Click(about, "Dismiss");
            check(!state.IsAccepted && openings == 1, "Reading About never accepts a new agreement");
        }
        finally { directory.Delete(true); }
    }
}
