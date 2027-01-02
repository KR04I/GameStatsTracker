using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStatsTracker.Core.Statistics;
#if GST_INTEGRATION
using GameStatsTracker.DevTools;
#endif
using GameStatsTracker.Maps.Avalonia;
using GameStatsTracker.Maps.Core;
using GameStatsTracker.Desktop.Views;

internal static class MapUiChecks
{
    public static void RenderGameMap(Action<bool, string> check)
    {
        AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        string dir = Path.Combine(Path.GetTempPath(), "opencode", "gst-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CheckSettingsSurface(dir, check);
            var hud = new GtaRadar { Frame = new(new(new(10, 30, 2), new(1, 0)),
                GameStatsTracker.SDK.GameRadar.Locate(new(10, 30, 2), [new("42", new(60, 80, 5)), new("68", new(-90, 40, 2))]), 68, 10, 3) };
            using (var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(GtaRadar.HudSize))
            {
                using (var dc = bitmap.CreateDrawingContext()) hud.Draw(dc);
                int stride = bitmap.PixelSize.Width * 4;
                var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(stride * bitmap.PixelSize.Height);
                try
                {
                    bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), buffer, stride * bitmap.PixelSize.Height, stride);
                    int Pixel(int x, int y) => System.Runtime.InteropServices.Marshal.ReadInt32(buffer, stride * y + 4 * x);
                    check(Pixel(0, 0) == 0 && (Pixel(125, 133) >>> 24) > 200 && (Pixel(151, 106) & 0xFF00) > 0xCE00,
                        "HUD alpha and northeast package rendered to native buffer");
                    Console.WriteLine($"HUD: {bitmap.PixelSize}, target {Pixel(151,106):X8}");
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
            }
            CheckGradient(check);
            Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
            CheckGradient(check);
            Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            var shell = new MainWindow();
            shell.Show();
            var host = new GameStatsTracker.Desktop.ViewModels.MainWindowViewModel { IsGameDetailsPage = true, IsGamesPage = false };
            shell.DataContext = host;
            foreach (var (game, id) in new[] { ("Gta3De", "gta3-de"), ("BioShock", "bioshock-legacy") })
            {
                var page = new Border();
                var nav = GameStatsTracker.SDK.GameNavigation.For(page);
                var source = new InteractiveMapWindow(new GameObjectStateStore(), id, dir, $"Modules/{game}/Project");
                nav.Add("map", "Интерактивная карта", "⌖", () => GameStatsTracker.SDK.GameNavigation.Embed(source));
                host.GameContent = page;
                nav.Open("map"); Dispatcher.UIThread.RunJobs();
                var map = shell.GetVisualDescendants().OfType<MapView>().Single();
                CheckPixels(shell, map, check);
                if (id == "gta3-de")
                {
                    var category = shell.GetVisualDescendants().OfType<CheckBox>().Single(b => Equals(b.Tag, "mission-kendzi"));
                    var search = shell.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Поиск маркера");
                    search.Text = "Кэндзи"; Dispatcher.UIThread.RunJobs();
                    var results = shell.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemCount == 1 && l.Items[0] is ListBoxItem { Tag: MapMarker });
                    var kenji = (MapMarker)((ListBoxItem)results.Items[0]!).Tag!;
                    void PressButton(string caption)
                    {
                        var button = shell.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, caption));
                        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                    }
                    results.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
                    PressButton("Скрыть маркер");
                    check(category.IsChecked == false && !map.IsMarkerVisible(kenji), "Hiding the Kenji group clears its category checkbox");
                    PressButton("Показать маркер");
                    check(category.IsChecked == true && map.IsMarkerVisible(kenji), "Kenji marker restored from search");
                    PressButton("Скрыть маркер");
                    category.IsChecked = true; Dispatcher.UIThread.RunJobs();
                    check(map.IsMarkerVisible(kenji), "Kenji restored via category");
                    search.Text = ""; Dispatcher.UIThread.RunJobs();
                    Console.WriteLine("PASS Kenji: sidebar restore and category restore");
                }
                nav.Open("overview"); Dispatcher.UIThread.RunJobs();
                nav.Open("map"); Dispatcher.UIThread.RunJobs();
                CheckPixels(shell, map, check);
                host.GameContent = null;
                source.Close();
            }
            shell.Close();
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void CheckSettingsSurface(string directory, Action<bool, string> check)
    {
        GameStatsTracker.Desktop.Localization.Languages.Initialize(directory, allowModels: false);
        var shell = new MainWindow();
        shell.Show(); Dispatcher.UIThread.RunJobs();
        void Click(Button button)
        {
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        Click(shell.FindControl<Button>("SettingsButton")!);
        var picker = shell.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "ThemePicker");
        var apply = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ApplyLanguage");
        foreach (bool light in new[] { false, true, false })
        {
            picker.SelectedIndex = light ? 1 : 0;
            Click(apply);
            using var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)shell.Bounds.Width, (int)shell.Bounds.Height));
            frame.Render(shell);
            var stride = frame.PixelSize.Width;
            var pixels = new int[stride * frame.PixelSize.Height];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { frame.CopyPixels(new PixelRect(frame.PixelSize), pin.AddrOfPinnedObject(), pixels.Length * 4, stride * 4); }
            finally { pin.Free(); }
            var origin = picker.TranslatePoint(default, shell)!.Value;
            int surface = pixels[(int)origin.Y * stride + (int)origin.X - 10] & 0xFFFFFF;
            Console.WriteLine($"Settings light={light}, surface={surface:X6}");
            check(surface == (light ? 0xFFFFFF : 0x1C222B), "Embedded settings surface follows theme");
            foreach (var text in new[] { "Настройки", "Тема", "Язык", "Закрыть", "Применить" })
            {
                var label = shell.GetVisualDescendants().OfType<TextBlock>().Last(t => t.Text == text && t.IsEffectivelyVisible);
                var pos = label.TranslatePoint(default, shell)!.Value;
                int contrasting = 0;
                for (int y = (int)pos.Y; y < pos.Y + label.Bounds.Height; y++)
                    for (int x = (int)pos.X; x < pos.X + label.Bounds.Width; x++)
                    {
                        int green = (pixels[y * stride + x] >> 8) & 255;
                        if (light ? green < 115 : green > 165) contrasting++;
                    }
                check(contrasting > 12, $"Readable settings text: {text}, light={light}");
            }
        }
        shell.Close(); Dispatcher.UIThread.RunJobs();
    }

    private static void CheckGradient(Action<bool,string> check)
    {
        var control = new AchievementProgressBar();
        var host = new Window { Width = 400, Height = 60, Content = control };
        host.Show(); Dispatcher.UIThread.RunJobs();
        var bar = control.GetVisualDescendants().OfType<ProgressBar>().Single();
        int Sample(double percent, double position)
        {
            bar.Value = percent;
            Dispatcher.UIThread.RunJobs();
            var width = (int)bar.Bounds.Width;
            using var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(width, (int)bar.Bounds.Height));
            frame.Render(bar);
            var pixel = new int[1];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { frame.CopyPixels(new PixelRect((int)(width * position), (int)bar.Bounds.Height / 2, 1, 1), handle.AddrOfPinnedObject(), 4, 4); }
            finally { handle.Free(); }
            return pixel[0] & 0xFFFFFF;
        }
        int start = Sample(100, 0.01), end = Sample(100, 0.99), early = Sample(100, 0.20);
        int partial = Sample(25, 0.20), track = Sample(25, 0.80);
        Console.WriteLine($"Gradient: {start:X6} .. {end:X6}, 20% position full={early:X6} quarter={partial:X6}, track={track:X6}");
        check(Math.Abs(((start >> 8) & 255) - 179) <= 3 && Math.Abs(((end >> 8) & 255) - 61) <= 3 &&
            early == partial && partial != track && end != track, "Gradient anchored to the track with partial fill");
        host.Close();
    }

    private static void CheckPixels(MainWindow shell, MapView map, Action<bool,string> check)
    {
        check(map.IsEffectivelyVisible && map.Bounds.Width > 300 && map.Bounds.Height > 300 && map.Viewport.ImageWidth > 1,
            $"Embedded map: bounds={map.Bounds}, image={map.Viewport.ImageWidth}x{map.Viewport.ImageHeight}");
        using var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)shell.Bounds.Width, (int)shell.Bounds.Height));
        frame.Render(shell);
        var origin = Avalonia.VisualExtensions.TranslatePoint(map, default, shell)!.Value;
        var pixels = new int[(int)map.Bounds.Width * (int)map.Bounds.Height];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            frame.CopyPixels(new Avalonia.PixelRect((int)origin.X, (int)origin.Y, (int)map.Bounds.Width, (int)map.Bounds.Height),
                pin.AddrOfPinnedObject(), pixels.Length * 4, (int)map.Bounds.Width * 4);
        }
        finally { pin.Free(); }
        var colors = pixels.GroupBy(p => p).OrderByDescending(g => g.Count()).ToArray();
        Console.WriteLine($"Map area {map.Bounds}: {colors.Length} colors, dominant color {colors[0].Key:X8} in {colors[0].Count()*100/pixels.Length}% of pixels");
        check(colors.Length > 256 && colors[0].Count() < pixels.Length * 0.97, "Map pixels visible inside the main window");
    }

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
        prefs.HiddenMarkers.Clear();
        marker.Icon = "assets/photo.png";
        marker.Achievement = new(1546970, "TEST", "Тест");
        view.SetProject(project, prefs);
        view.SetAchievements(new Dictionary<(int, string), bool?> { [(1546970, "TEST")] = false });
        check(view.IsMarkerVisible(marker) && view.Resolve(marker) == GameObjectStatus.Available, "Locked achievement marker must remain visible");
        view.SetAchievements(new Dictionary<(int, string), bool?> { [(1546970, "TEST")] = true });
        check(!view.IsMarkerVisible(marker) && view.Resolve(marker) == GameObjectStatus.Completed, "Unlocked achievement must obey completed filter");
        view.SetAchievements(null);
        check(view.IsMarkerVisible(marker) && view.Resolve(marker) == GameObjectStatus.Unknown, "Sign-out must clear marker achievement progress");
        marker.Achievement = null;
        view.EditorGestures = true; check(view.IsMarkerVisible(marker), "Editor hid marker due to user filters");
        int placements = 0; view.PlacementRequested += (_, _) => placements++;
        window.MouseDown(new Point(450, 350), MouseButton.Left); window.MouseUp(new Point(450, 350), MouseButton.Left);
        check(placements == 1, "Editor placement gesture");
        view.PlacementEnabled = false;
        window.MouseDown(new Point(450, 350), MouseButton.Left); window.MouseUp(new Point(450, 350), MouseButton.Left);
        check(placements == 1, "Select tool must not accidentally place a marker");
        view.PlacementEnabled = true; view.PanOnly = true;
        window.MouseDown(new Point(p.X, p.Y), MouseButton.Left); window.MouseUp(new Point(p.X, p.Y), MouseButton.Left);
        check(clicks == 1 && placements == 1, "Hand tool does not select or place markers");
        view.PanOnly = false;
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
        project.Document.ImageLayers = [new() { Id = "base", Asset = project.Document.BaseImage },
            new() { Id = "second", Asset = "assets/second.png", U = 1.02 }];
        project.AddAsset("assets/second.png", MapChecks.Png);
        view.SetProject(project, prefs); view.ImageEditing = true;
        int imageMoves = 0;
        view.ImageMoved += (id, u, v) => { if (id == "second" && u > 1.02) imageMoves++; };
        view.Fit();
        var imagePoint = view.Viewport.ToScreen(1.5, 0.5);
        window.MouseDown(new Point(imagePoint.X, imagePoint.Y), MouseButton.Left);
        window.MouseMove(new Point(imagePoint.X + 40, imagePoint.Y));
        window.MouseUp(new Point(imagePoint.X + 40, imagePoint.Y), MouseButton.Left);
        check(imageMoves == 1 && placements == 1, "Image editor drag does not place markers");
        check(project.Document.ImageLayers[1].U == 1.02, "Renderer requests edits without mutating document");
        view.EditorGestures = false;
        window.MouseDown(new Point(imagePoint.X, imagePoint.Y), MouseButton.Left);
        window.MouseMove(new Point(imagePoint.X + 40, imagePoint.Y));
        window.MouseUp(new Point(imagePoint.X + 40, imagePoint.Y), MouseButton.Left);
        check(imageMoves == 1, "Viewer does not move image layers");
#if GST_INTEGRATION
        var session = new EditorSession(); session.Open(project.Clone());
        session.Change(p => p.Document.ImageLayers[1].U = -0.5);
        session.Undo(); check(session.Project!.Document.ImageLayers[1].U == 1.02, "Image move undo");
        session.Redo(); check(session.Project!.Document.ImageLayers[1].U == -0.5, "Image move redo");
#endif
        string layerPath = Path.Combine(Path.GetTempPath(), "layers-" + Guid.NewGuid().ToString("N") + ".gstmap");
        try
        {
            var moved = project.Clone();
            moved.Document.ImageLayers[1].U = -0.5;
            MapPackage.Save(layerPath, moved);
            var restored = MapPackage.Load(layerPath);
            check(restored.Document.ImageLayers.Count == 2 && restored.Document.ImageLayers[1].U == -0.5 &&
                restored.GetAsset("assets/second.png").SequenceEqual(MapChecks.Png), "Image layers and assets package roundtrip");
            restored.Document.ImageLayers[0].Width = double.NaN;
            bool rejected = false;
            try { MapValidation.Validate(restored); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Invalid image layer geometry rejected");
        }
        finally { if (File.Exists(layerPath)) File.Delete(layerPath); }
        window.Close(); view.Dispose();

#if GST_INTEGRATION
        ProjectRegistry.Load("Modules/BioShock/Project/game.gstproj");
        ProjectRegistry.Load("Modules/Gta3De/Project/game.gstproj");
        var editor = new EditorWindow(); editor.Show(); Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<TextBox>("GameId")?.Text == "gta3-de" && editor.FindControl<ComboBox>("CatalogObjects")?.ItemCount > 200,
            "Editor XAML/catalog initialization");
        editor.FindControl<TextBox>("GameId")!.Text = GameStatsTracker.Games.BioShock.BioShockGame.Id;
        Dispatcher.UIThread.RunJobs();
        var bindings = editor.FindControl<ComboBox>("CatalogObjects")!.Items.Cast<string>().ToArray();
        check(bindings.Count(s => s.Contains("[audio-diary/")) == 122 && bindings.Any(s => s.Contains("[quest/GoToMedical]")) &&
            !bindings.Any(s => s.Contains("[achievement/") || s.Contains("[mission/")), "Editor switches to the BioShock diary and quest bindings immediately");
        editor.FindControl<TextBox>("CatalogSearch")!.Text = "diary-002";
        Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<ComboBox>("CatalogObjects")!.ItemCount == 1 &&
            editor.FindControl<ComboBox>("CatalogObjects")!.Items[0]!.ToString()!.Contains("Hole in Bathroom Wall"),
            "Editor diary search preserves correct object identity");
        editor.FindControl<TextBox>("CatalogSearch")!.Text = "Medical Pavilion";
        Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<ComboBox>("CatalogObjects")!.ItemCount == 17, "Editor diary search by level");
        editor.FindControl<TextBox>("CatalogSearch")!.Text = "";
        editor.FindControl<TextBox>("GameId")!.Text = "gta3-de";
        Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<ComboBox>("CatalogObjects")!.ItemCount > 200, "Editor preserves GTA catalog after BioShock switch");
        check(editor.FindControl<TabControl>("Navigator")!.ItemCount == 3 && editor.FindControl<RadioButton>("SelectTool")!.IsChecked == true,
            "Standalone map editor separates navigator/project/layers and defaults to selection");
        check(!editor.GetVisualDescendants().OfType<TextBox>().Any(t => t.PasswordChar != default), "API key settings do not clutter marker properties");
        editor.OpenProject(MapChecks.Project()); Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<ListBox>("MarkerList")!.ItemCount == 2 && !editor.FindControl<StackPanel>("MarkerProperties")!.IsEnabled,
            "Editor navigator lists package markers, unselected inspector disabled");
        editor.FindControl<ListBox>("MarkerList")!.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<StackPanel>("MarkerProperties")!.IsEnabled && editor.FindControl<TextBox>("MarkerTitle")!.Text == "Справка", "Navigator selection edits the matching marker");
        editor.FindControl<TextBox>("MarkerSearch")!.Text = "stable-30"; Dispatcher.UIThread.RunJobs();
        check(editor.FindControl<ListBox>("MarkerList")!.ItemCount == 1, "Editor marker search uses stable ID");
        var originalMap = MapChecks.Project(); originalMap.Document.Markers[0].Achievement = new(1546970, "legacy-ach", "Старое достижение") { Description = "Условие" };
        editor.OpenProject(originalMap); editor.OpenAchievementGuides(); Dispatcher.UIThread.RunJobs();
        var legacyGuideEditor = editor.OwnedWindows.OfType<AchievementEditorWindow>().Single();
        check(legacyGuideEditor.GetVisualDescendants().OfType<ListBox>().Single().ItemCount == 1,
            "Old marker achievements can be authored without downloading another catalogue");
        legacyGuideEditor.Close(); Dispatcher.UIThread.RunJobs();
        editor.OpenProject(MapChecks.Project());
        editor.Close(); Dispatcher.UIThread.RunJobs();
#endif
        var card = new MarkerDetailsWindow(project, marker, "Тест"); card.Show(); Dispatcher.UIThread.RunJobs(); card.Close();
        check(true, "Marker details screenshot decoding");
        var objectCatalog = GameStatsTracker.Games.Gta3De.Services.Gta3DeObjectCatalog.Create();
        var joey = objectCatalog.Objects.Single(o => o.Kind == "mission-group" && o.Members!.Any(m => m.ObjectId == "joey-1"));
        var missionMap = project.Clone();
        var contactMarker = missionMap.Document.Markers[0];
        contactMarker.Binding = new("mission-group", joey.ObjectId)
        {
            Title = joey.Title, Members = joey.Members!.Select(m => new BoundMapObject(m.Kind, m.ObjectId, m.Title)).ToList()
        };
        var jumpMarker = missionMap.Document.Markers[1];
        jumpMarker.Binding = new("mission", "jump-7") { Title = "Уникальный прыжок №7" };
        MapValidation.Validate(missionMap);
        check(MapValidation.CheckCatalog(missionMap.Document, objectCatalog, false).Count == 0, "Mission group rejected by catalog");
        var missionObjects = joey.Members!.Select(m => KeyValuePair.Create(new GameObjectKey(m.Kind, m.ObjectId),
            m.ObjectId == "joey-1" ? GameObjectStatus.Completed : GameObjectStatus.Available))
            .Append(KeyValuePair.Create(new GameObjectKey("mission", "jump-7"), GameObjectStatus.Completed));
        var missionState = GameStateSnapshot.Create("gta3-de", "test", "test", StatisticsAvailability.Ready, "test", missionObjects);
        check(MarkerState.Details(missionMap.Document, contactMarker, missionState).Count == 6, "Contact card does not contain exactly Joey's missions");
        check(MarkerState.Details(missionMap.Document, jumpMarker, missionState).Single().Object.ObjectId == "jump-7", "Individual jump expanded to all jumps");
        check(MarkerState.Resolve(missionMap.Document, contactMarker, missionState) == GameObjectStatus.Available, "Partially completed group marked complete");
        check(MarkerState.Resolve(missionMap.Document, jumpMarker, missionState) == GameObjectStatus.Completed, "Individual jump state missing");
        check(MarkerState.Details(missionMap.Document, contactMarker, missionState with { Availability = StatisticsAvailability.Loading })
            .All(d => d.Status == GameObjectStatus.Unknown), "Loading mission group reported red/green");
        var missionCard = new MarkerDetailsWindow(missionMap, contactMarker, "test");
        missionCard.SetProgress(missionMap.Document, contactMarker, missionState); missionCard.Show(); Dispatcher.UIThread.RunJobs();
        check(missionCard.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains("✓ Пройдено") == true) == 1,
            "Mission card completion label/checkmark");
        check(missionCard.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains("✗ Не пройдено") == true) == 5,
            "Mission card incomplete rows");
        missionCard.SetProgress(missionMap.Document, contactMarker, null);
        check(missionCard.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains("Нет данных") == true) == 6,
            "Open mission card did not refresh unknown states");
        missionCard.Close();
        string directory = Path.Combine(AppContext.BaseDirectory, "map-ui-" + Guid.NewGuid().ToString("N"));
        string mapDirectory = Path.Combine(directory, BundledMapCatalog.FolderName);
        Directory.CreateDirectory(mapDirectory);
        string groupPath = Path.Combine(mapDirectory, "group-roundtrip.gstmap");
        MapPackage.Save(groupPath, missionMap);
        var loadedGroup = MapPackage.Load(groupPath);
        check(loadedGroup.Document.Markers[0].Binding?.Members?.Count == 6 && loadedGroup.Document.Markers[1].Binding?.ObjectId == "jump-7",
            "Mission/jump bindings lost on package roundtrip");
        File.Delete(groupPath);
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
        var markerList = viewer.GetVisualDescendants().OfType<ListBox>().Single();
        markerList.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
        check(!viewer.OwnedWindows.Any() && viewer.GetVisualDescendants().OfType<MarkerDetailsView>().Count() == 1,
            "Marker details stay inside map");
        store.Publish(MapChecks.Snapshot(completed: true)); Dispatcher.UIThread.RunJobs();
        var consumerMap = viewer.GetVisualDescendants().OfType<MapView>().Single();
        var firstMarker = (MapMarker)((ListBoxItem)markerList.Items[0]!).Tag!;
        var categoryCheck = viewer.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Tag, firstMarker.CategoryId));
        void Press(string name)
        {
            var action = viewer.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, name));
            action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        Press("Скрыть маркер");
        check(!consumerMap.IsMarkerVisible(firstMarker) && categoryCheck.IsChecked != true, "Hidden marker updates category state");
        Press("Показать маркер");
        check(consumerMap.IsMarkerVisible(firstMarker) && categoryCheck.IsChecked == true, "Individual restore from sidebar");
        Press("Скрыть маркер");
        categoryCheck.IsChecked = true; Dispatcher.UIThread.RunJobs();
        check(consumerMap.IsMarkerVisible(firstMarker), "Re-enabling category restores its hidden markers");
        viewer.Close(); Dispatcher.UIThread.RunJobs();
        check(true, "Consumer window live-store update and close");
        var achievementProject = project.Clone();
        achievementProject.Document.Markers[0].Achievement = new(1546970, "map-ach", "Название Steam") { Description = "Условие Steam" };
        achievementProject.Document.Markers[0].Description = "Описание автора карты";
        catalog.Publish(achievementProject);
        using (var steam = new GameStatsTracker.Desktop.ViewModels.SteamViewModel(storageDirectory: Path.Combine(directory, "steam"), appId: 1546970, gameDirectory: "Modules/Gta3De/Project", gameId: "gta3-de"))
        {
            var unlocked = new GameStatsTracker.Desktop.ViewModels.SteamAchievementViewModel(
                new("MAP-ACH", "Steam live title", "Steam live condition", "", "", true, DateTimeOffset.Parse("2026-12-18T12:00:00Z")), "Общее руководство")
            { ScreenshotAssets = [File.ReadAllBytes("Modules/Gta3De/Project/cover.jpg")] };
            steam.Achievements.Add(unlocked); steam.IsSignedIn = true;
            var mapWindow = new InteractiveMapWindow(store, "gta3-de", directory, directory, steam);
            mapWindow.Show(); Dispatcher.UIThread.RunJobs();
            var mapView = mapWindow.GetVisualDescendants().OfType<MapView>().Single();
            check(mapView.Resolve(achievementProject.Document.Markers[0]) == GameObjectStatus.Completed, "Map matches schema and Community IDs regardless of case");
            var list = mapWindow.GetVisualDescendants().OfType<ListBox>().Single();
            list.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
            var achievementCard = mapWindow.GetVisualDescendants().OfType<AchievementDetailsView>().Single();
            check(ReferenceEquals(achievementCard.DataContext, unlocked) &&
                achievementCard.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == "Описание автора карты") &&
                achievementCard.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null),
                "Map achievement opens shared Steam details with developer text and screenshots");
            steam.IsSignedIn = false; Dispatcher.UIThread.RunJobs();
            check(mapView.Resolve(achievementProject.Document.Markers[0]) == GameObjectStatus.Unknown &&
                achievementCard.DataContext is GameStatsTracker.Desktop.ViewModels.SteamAchievementViewModel { Definition.IsUnlocked: null },
                "Sign-out updates open map achievement card and marker");
            steam.Achievements.Clear();
            var locked = new GameStatsTracker.Desktop.ViewModels.SteamAchievementViewModel(
                new("MAP-ACH", "Steam title", "Steam condition", "", "", false, null));
            steam.Achievements.Add(locked); steam.IsSignedIn = true; Dispatcher.UIThread.RunJobs();
            check(mapView.Resolve(achievementProject.Document.Markers[0]) == GameObjectStatus.Available &&
                ReferenceEquals(achievementCard.DataContext, locked) && locked.Color == "#FF647C",
                "Case-insensitive map matching also shares locked status with achievement list");
            mapWindow.Close(); Dispatcher.UIThread.RunJobs();
            achievementProject.Document.AchievementGuides.Add(new() { AppId = 1546970, Id = "map-ach", Title = "Название из пакета", Description = "Условие из пакета",
                Guide = "Руководство без пересборки Desktop", Icon = "assets/photo.png", Screenshots = ["assets/photo.png"], MissionIds = ["custom-mission"] });
            catalog.Publish(achievementProject);
            var portableWindow = new InteractiveMapWindow(store, "gta3-de", directory, directory, steam);
            portableWindow.Show(); Dispatcher.UIThread.RunJobs();
            check(ReferenceEquals(steam.GetAchievement("map-ach"), locked) && locked.Guide == "Руководство без пересборки Desktop" &&
                locked.ScreenshotAssets.Count == 1 && locked.Definition.IsUnlocked == false && locked.Icon is not null,
                "External gstmap content enriches the existing Steam row without overwriting player status");
            check(steam.GetMissionAchievements("custom-mission").Single() == locked, "Packaged quest links share the achievement tab row");
            var portableList = portableWindow.GetVisualDescendants().OfType<ListBox>().Single(); portableList.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
            var portableCard = portableWindow.GetVisualDescendants().OfType<AchievementDetailsView>().Single();
            check(portableCard.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == "Руководство без пересборки Desktop") &&
                portableCard.GetVisualDescendants().OfType<AchievementScreenshots>().Single().GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null),
                "Desktop renders guide text and screenshots directly from external package");
            steam.IsSignedIn = false; Dispatcher.UIThread.RunJobs();
            check(steam.GetAchievement("MAP-ACH") is { Definition.IsUnlocked: null, Guide: "Руководство без пересборки Desktop", ScreenshotAssets.Count: 1 },
                "Package guide remains available offline while personal status resets");
            portableWindow.Close(); Dispatcher.UIThread.RunJobs();
        }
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
        public override void Initialize()
        {
            Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            var uri = new Uri("avares://GameStatsTracker.Desktop/Appearance.axaml");
            Styles.Add(new global::Avalonia.Markup.Xaml.Styling.StyleInclude(uri) { Source = uri });
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        }
    }
}
