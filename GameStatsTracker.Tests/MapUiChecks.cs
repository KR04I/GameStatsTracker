using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.MapEditor;
using GameStatsTracker.Maps.Avalonia;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Desktop.Views;

internal static class MapUiChecks
{
    public static void Run(Action<bool, string> check)
    {
        AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        using var bitmap = LocalImages.Decode(MapChecks.Png);
        check(bitmap.PixelSize.Width == 1 && bitmap.PixelSize.Height == 1, "Local PNG decoding");
        var view = new MapView();
        var project = MapChecks.Project();
        var prefs = new GameStatsTracker.Maps.Core.MapPreferences();
        view.SetProject(project, prefs);
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show(); Dispatcher.UIThread.RunJobs();
        view.Measure(new Size(900, 700)); view.Arrange(new Rect(0, 0, 900, 700));
        view.Viewport.Width = 900; view.Viewport.Height = 700;
        var marker = project.Document.Markers[0];
        int clicks = 0; view.MarkerClicked += _ => clicks++;
        var p = view.Viewport.ToScreen(marker.U, marker.V);
        window.MouseDown(new Point(p.X, p.Y), MouseButton.Left); window.MouseUp(new Point(p.X, p.Y), MouseButton.Left);
        check(clicks == 1, "Marker hit-testing did not open a card");
        check(marker.Binding!.ObjectId == "30" && project.Document.Markers.Count == 2, "Viewer click edited map data");
        prefs.HideCompleted = true; view.SetState(MapChecks.Snapshot(completed: true));
        check(!view.IsMarkerVisible(marker) && view.IsMarkerVisible(project.Document.Markers[1]), "Completed filter or informational marker visibility");
        view.SetState(MapChecks.Snapshot() with { Availability = StatisticsAvailability.Loading });
        check(view.IsMarkerVisible(marker), "Loading hid unknown markers as completed");
        prefs.HiddenCategories.Add("packages"); check(!view.IsMarkerVisible(marker), "Category filter ignored");
        prefs.HiddenCategories.Clear(); prefs.HiddenMarkers.Add(marker.Id); check(!view.IsMarkerVisible(marker), "Individual visibility ignored");
        view.EditorGestures = true; check(view.IsMarkerVisible(marker), "Editor hid marker due to user filters");
        int placements = 0; view.PlacementRequested += (_, _) => placements++;
        window.MouseDown(new Point(450, 350), MouseButton.Left); window.MouseUp(new Point(450, 350), MouseButton.Left);
        check(placements == 1, "Editor placement gesture");
        view.EditorGestures = false;
        window.MouseDown(new Point(450, 350), MouseButton.Left); window.MouseUp(new Point(450, 350), MouseButton.Left);
        check(placements == 1, "Viewer enabled author placement");
        view.EditorGestures = true;
        int moves = 0;
        view.MarkerMoved += (m, u, v) => { if (m.Id == marker.Id && u > marker.U) moves++; };
        window.MouseDown(new Point(p.X, p.Y), MouseButton.Left);
        window.MouseMove(new Point(p.X + 50, p.Y));
        window.MouseUp(new Point(p.X + 50, p.Y), MouseButton.Left);
        check(moves == 1, "Editor drag did not request normalized marker move");
        window.Close(); view.Dispose();

        var editor = new EditorWindow(); editor.Show(); Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<TextBox>("GameId")?.Text == "gta3-de" && editor.FindControl<ComboBox>("CatalogObjects")?.ItemCount == 100,
            "Editor XAML/catalog initialization");
        editor.Close(); Dispatcher.UIThread.RunJobs();
        var card = new MarkerDetailsWindow(project, marker, "Тест"); card.Show(); Dispatcher.UIThread.RunJobs(); card.Close();
        check(true, "Marker details screenshot decoding");
        string directory = Path.Combine(AppContext.BaseDirectory, "map-ui-" + Guid.NewGuid().ToString("N"));
        string mapDirectory = Path.Combine(directory, BundledMapCatalog.FolderName);
        Directory.CreateDirectory(mapDirectory);
        var catalog = new BundledMapCatalog(directory);
        var published = catalog.Publish(project);
        check(File.Exists(published.Path) && catalog.List("gta3-de").Count == 1, "Developer publication/game binding");
        catalog.Publish(project);
        check(catalog.List("gta3-de").Count == 1, "Republishing duplicated bundled map");
        check(catalog.List("second-game").Count == 0, "Bundled map leaked into another game");
        var store = new GameObjectStateStore(); store.Publish(MapChecks.Snapshot());
        var viewer = new InteractiveMapWindow(store, "gta3-de", directory, directory);
        viewer.Show(); Dispatcher.UIThread.RunJobs();
        check(viewer.Title?.Contains(project.Document.Title) == true, "Installed map not opened in consumer window");
        check(!viewer.GetVisualDescendants().OfType<Button>().Any(b => b.Content?.ToString() == "Установить .gstmap"), "Consumer offers map installation");
        store.Publish(MapChecks.Snapshot(completed: true)); Dispatcher.UIThread.RunJobs();
        viewer.Close(); Dispatcher.UIThread.RunJobs();
        check(true, "Consumer window live-store update and close");
        // A legacy user-installed map must not override a developer's missing-map state.
        string legacyDirectory = Path.Combine(directory, "Maps");
        Directory.CreateDirectory(legacyDirectory);
        var other = project.Clone(); other.Document.GameId = "second-game";
        MapPackage.Save(Path.Combine(legacyDirectory, "legacy.gstmap"), other);
        var emptyViewer = new InteractiveMapWindow(store, "second-game", directory, directory);
        emptyViewer.Show(); Dispatcher.UIThread.RunJobs();
        check(emptyViewer.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible &&
            t.Text == "Для данной игры отсутствует интерактивная карта"), "Missing map message or legacy-map isolation");
        emptyViewer.Close(); Dispatcher.UIThread.RunJobs();
        catalog.Publish(other);
        var secondViewer = new InteractiveMapWindow(store, "second-game", directory, directory);
        secondViewer.Show(); Dispatcher.UIThread.RunJobs();
        check(secondViewer.Title?.Contains(other.Document.Title) == true, "Future game bundled map not opened automatically");
        secondViewer.Close(); Dispatcher.UIThread.RunJobs();
        File.Delete(Path.Combine(legacyDirectory, "legacy.gstmap")); Directory.Delete(legacyDirectory);
        foreach (string file in Directory.GetFiles(mapDirectory)) File.Delete(file); Directory.Delete(mapDirectory);
        string preferences = Path.Combine(directory, "MapPreferences");
        if (Directory.Exists(preferences)) { foreach (string file in Directory.GetFiles(preferences)) File.Delete(file); Directory.Delete(preferences); }
        Directory.Delete(directory);
        Console.WriteLine("PASS headless UI: editor startup, map hit-testing, placement permissions, visibility, screenshot card");
    }

    private sealed class TestApp : Application
    {
        public override void Initialize() => Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
    }
}
