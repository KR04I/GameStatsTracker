using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core;
using GameStatsTracker.Core.Steam;
using GameStatsTracker.Desktop.Localization;
using GameStatsTracker.Desktop.Views;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.Maps.Core;

internal static class LocalizationChecks
{
    internal static void Run(Action<bool, string> check, bool real)
    {
        string dir = Path.Combine(Path.GetTempPath(), "opencode", "gst-language-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            if (real) TestTranslation(dir, check);
            string settings = Path.Combine(dir, "language.txt");
            File.WriteAllText(settings, "en");
            Languages.Initialize(dir, allowModels: false);
            var shell = new MainWindow();
            shell.Show(); Dispatcher.UIThread.RunJobs();
            check(shell.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == "Settings"), "Main window uses saved language on startup");
            var settingsButton = shell.FindControl<Button>("SettingsButton")!;
            check(settingsButton.BorderBrush is not Avalonia.Media.ISolidColorBrush outline || outline.Color != Avalonia.Media.Color.Parse("#003DC7"),
                "Ordinary buttons use the theme's standard border");
            settingsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var theme = shell.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "ThemePicker");
            var apply = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ApplyLanguage");
            check(theme.SelectedIndex == 0 && shell.GetVisualDescendants().OfType<ComboBox>().Any(c => c.Name == "LanguagePicker"), "Theme and language in one settings panel");
            theme.SelectedIndex = 1;
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            check(shell.Background is Avalonia.Media.ISolidColorBrush light && light.Color == Avalonia.Media.Color.Parse("#F2F5FA") &&
                File.ReadAllText(Path.Combine(dir, "theme.txt")) == "light", "Applying Light updates existing controls and persists theme");
            Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            GameStatsTracker.Desktop.ThemeSettings.Initialize(dir);
            check(GameStatsTracker.Desktop.ThemeSettings.Light, "Saved theme restored");
            theme.SelectedIndex = 0;
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            check(shell.Background is Avalonia.Media.ISolidColorBrush dark && dark.Color == Avalonia.Media.Color.Parse("#101216"), "Dark theme restored live");
            shell.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Закрыть")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var overview = new Border();
            var nav = GameStatsTracker.SDK.GameNavigation.For(overview);
            int created = 0;
            nav.Add("test", "Test", "*", () => { created++; return new TextBox { Name = "TestSection" }; });
            nav.Add("hidden", "Hidden", "-", () => new Border(), () => false);
            shell.ResetSections(overview);
            nav.Open("test"); Dispatcher.UIThread.RunJobs();
            var active = shell.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "test"));
            check(active.Background is Avalonia.Media.ISolidColorBrush selected && selected.Color == Avalonia.Media.Color.Parse("#0D646E"),
                "Active navigation button uses dark teal");
            nav.Open("overview"); Dispatcher.UIThread.RunJobs();
            check(!active.Classes.Contains("currentSection"), "Selection follows navigation");
            nav.Open("test"); Dispatcher.UIThread.RunJobs();
            var testBox = shell.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "TestSection");
            testBox.Text = "state";
            nav.Open("overview"); nav.Open("test"); Dispatcher.UIThread.RunJobs();
            check(created == 1 && testBox.Text == "state" && testBox.IsEffectivelyVisible && !shell.OwnedWindows.Any(), "Embedded navigation preserves state");
            check(shell.GetVisualDescendants().OfType<Button>().All(b => !Equals(b.Tag, "hidden")), "Game hides unsupported sections");
            bool dismissed = false;
            check(GameStatsTracker.Maps.Avalonia.InlineLayer.TryShow(testBox, new Border(), () => dismissed = true), "Inline layer opens in shell");
            Dispatcher.UIThread.RunJobs();
            shell.GetVisualDescendants().OfType<Button>().Last(b => Equals(b.Content, "×")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            check(dismissed && testBox.IsEffectivelyEnabled, "Closing overlay restores section");
            shell.ResetSections(null); nav.Open("test"); Dispatcher.UIThread.RunJobs();
            check(!shell.GetVisualDescendants().Contains(testBox), "Old game navigation is disconnected");
            var bound = new TextBlock();
            var source = new TextBox { Text = "Сюжетное" };
            bound.Bind(TextBlock.TextProperty, source.GetObservable(TextBox.TextProperty));
            check(bound.Text == "Story", "Translation does not overwrite original text source");
            source.Text = "Пропускаемое";
            check(bound.Text == "Missable", "Translated bindings remain live");
            using var http = new HttpClient(new SteamCatalogChecks.Handler(request =>
            {
                check(request.RequestUri!.Query == "?l=english", "Steam schema follows selected language");
                return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(SteamCatalogChecks.Page()) };
            }));
            SteamCommunityAchievementCatalog.LoadAsync(http, 409710).GetAwaiter().GetResult();
            check(TrackerLanguage.Text("01. Пролог · Продолжить\r\nКак получить") == "01. Prologue · Continue\r\nHow to unlock",
                "Numbered route headings and Windows line breaks retain formatting");
            Languages.Select(Languages.Options[0]); Dispatcher.UIThread.RunJobs();
            check(bound.Text == "Пропускаемое" && source.Text == bound.Text && shell.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == "Настройки"),
                "Russian source restored for controls created in English");
            shell.Close();
            File.WriteAllText(settings, "bad"); Languages.Initialize(dir, allowModels: false);
            check(TrackerLanguage.Code == "ru", "Unsupported language falls back to Russian");
            Console.WriteLine("PASS localization: settings, controls, live updates, Steam locale and fallback");
        }
        finally
        {
            Languages.Select(Languages.Options[0]); Languages.Stop();
            Directory.Delete(dir, true);
        }
    }

    private static void TestTranslation(string directory, Action<bool, string> check)
    {
        string model = Path.Combine(directory, "Translation", "en");
        Directory.CreateDirectory(model);
        var fixture = Environment.GetEnvironmentVariable("GST_TRANSLATION_FIXTURE");
        if (fixture is not null) foreach (var asset in ModelFiles.English.Assets)
        {
            string name = Path.GetFileName(asset.Path);
            if (File.Exists(Path.Combine(fixture, name))) File.Copy(Path.Combine(fixture, name), Path.Combine(model, name));
        }
        const string example = "Найдите ключ и откройте дверь.";
        using (var client = new HttpClient()) Task.Run(() => ModelFiles.English.PrepareAsync(model, client, default)).GetAwaiter().GetResult();
        using (var translator = new LocalTranslator(model, ModelFiles.English))
        {
            var output = translator.Translate(example, default);
            Console.WriteLine($"PASS model output: {example} → {output}");
            check(output.Contains("key", StringComparison.OrdinalIgnoreCase) && output.Contains("door", StringComparison.OrdinalIgnoreCase), "Real offline model translates a new instruction");
        }
        Languages.Initialize(directory);
        var project = MapChecks.Project();
        project.Document.AchievementGuides.Add(new() { AppId = 123, Id = "key", Title = "Ключ", Description = "Откройте дверь", Guide = example, Icon = "assets/photo.png" });
        project.Document.AchievementRoutes[123] = new() { DefaultId = "main", Items = [new()
        {
            Id = "main", Title = "По главам", Stages = [new() { Id = "room", Title = "Закрытая комната",
                Entries = [new() { Id = "key", Note = example }] }]
        }] };
        var handler = new SteamCatalogChecks.Handler(request =>
        {
            check(request.RequestUri!.AbsoluteUri == "https://steamcommunity.com/stats/123/achievements/?l=english", "Localized public schema needs only AppID");
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(SteamCatalogChecks.Page(123, "KEY")) };
        });
        using var http = new HttpClient(handler);
        using var vm = new SteamViewModel(storageDirectory: directory, appId: 123, http: http);
        vm.LoadMapContent(project);
        var window = new AchievementsWindow { DataContext = vm };
        window.Show(); Dispatcher.UIThread.RunJobs();
        var control = window.FindControl<SelectableTextBlock>("StageNote")!;
        var actions = window.FindControl<TextBlock>("StageAction")!;
        Languages.Select(Languages.Options[1]);
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while ((control.Text == example || Languages.HasRussian(actions.Text) || vm.GetAchievement("key").Definition.Title == "Ключ") && !Languages.Failed && wait.Elapsed < TimeSpan.FromSeconds(35))
        { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
        check(control.Text!.Contains("door", StringComparison.OrdinalIgnoreCase) && actions.Text!.StartsWith("01. ") &&
            actions.Text.Contains("room", StringComparison.OrdinalIgnoreCase) && actions.Text.EndsWith(" · Unlock") &&
            window.FindControl<AchievementDetailsView>("Details")!.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == control.Text),
            $"New route step and guide rendered in English: {control.Text} / {actions.Text}");
        check(vm.Routes.Items[0].Stages[0].Title == "Закрытая комната" && vm.GetAchievement("key").Guide == example &&
            File.Exists(Path.Combine(model, "translations-v1.jsonl")), "Offline translation cached separately from Russian originals");
        check(vm.GetAchievement("key").Definition is { Title: "Toaster & <Tub>", Description: "Shock an enemy in the water.", IsUnlocked: null } && vm.Achievements.Count == 0,
            "Official Steam names and requirements take precedence without creating progress");
        Languages.Select(Languages.Options[0]);
        check(control.Text == example && vm.GetAchievement("key").Definition.Title == "Ключ", "Source survives asynchronous translation and language switch");
        Languages.Select(Languages.Options[1]);
        wait.Restart();
        while ((control.Text == example || Languages.Loading || vm.GetAchievement("key").Definition.Title == "Ключ") && wait.Elapsed < TimeSpan.FromSeconds(15))
        { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
        check(control.Text!.Contains("door", StringComparison.OrdinalIgnoreCase) && !Languages.Failed && handler.Calls == 1 &&
            vm.GetAchievement("key").Definition.Title == "Toaster & <Tub>", "Reopen uses the cached route, Steam titles and model offline");
        Languages.Select(Languages.Options[0]);
        window.Close(); Dispatcher.UIThread.RunJobs();
    }
}
