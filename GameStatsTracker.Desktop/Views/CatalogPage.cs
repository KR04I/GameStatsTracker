using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using GameStatsTracker.Core.Statistics;
using GameStatsTracker.Desktop.ViewModels;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

/// <summary>Content-only tracker: no per-game code is needed for hand-authored checklists.</summary>
internal sealed class CatalogPage(string id) : IGamePage
{
    private readonly StackPanel _body = new() { Spacing = 14 };
    private readonly TextBlock _error = new() { Foreground = Brushes.OrangeRed };
    private readonly Dictionary<string,TextBlock> _status = [];
    private HashSet<string> _done = [];
    private GameContext _context = null!;
    private AchievementsWindow? _achievements;
    private InteractiveMapWindow? _map;
    public SteamViewModel Steam { get; private set; } = null!;
    public string GameId => id;
    public Control Page => _body;
    private string FileName => Path.Combine(_context.UserDataDirectory, "manual.json");

    public void Start(GameContext context)
    {
        _context = context;
        var p = context.Project;
        if (File.Exists(FileName)) _done = JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(FileName)) ?? [];
        Steam = new(appId: p.SteamAppId ?? 0, gameDirectory: context.GameDirectory, gameId: id);
        Steam.AchievementsChanged += Publish;
        var tools = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12 };
        _body.Children.Add(tools);
        void Add(string label, Action click)
        {
            var b = new Button { Content = label };
            b.Click += (_, _) => click();
            tools.Children.Add(b);
        }
        Add("← Назад", context.Back);
        var navigation = GameNavigation.For(Page);
        if (Directory.Exists(Path.Combine(context.GameDirectory, "BundledMaps")))
        {
            navigation.Add("map", "Интерактивная карта", "⌖", () => GameNavigation.Embed(
                _map = new(context.States, id, applicationDirectory: context.GameDirectory, steam: Steam)));
            Add("Карта", () => navigation.Open("map"));
        }
        if (p.SteamAppId is not null)
        {
            navigation.Add("achievements", "Достижения", "★", () => GameNavigation.Embed(_achievements = new() { DataContext = Steam }));
            Add("Достижения", ShowAchievements);
        }
        _body.Children.Add(new TextBlock { Text = p.Title, FontSize = 28, Foreground = Brushes.White });
        _body.Children.Add(_error);
        var titles = p.Catalog.Objects.ToDictionary(GameProject.Key, o => o.Title);
        var sections = p.Sections.Length > 0 ? p.Sections : p.Catalog.Objects.Select(o => o.Kind).Distinct().Select(k => new Section(k,k));
        foreach (var section in sections)
        {
            var items = new StackPanel { Spacing = 8 };
            foreach (var o in p.Catalog.Objects.Where(x => x.Kind == section.Kind))
            {
                var key = GameProject.Key(o);
                var related = p.Related(key).Select(k => titles[k]).ToList();
                string caption = o.Title + (o.Description is { Length: > 0 } ? "\n" + o.Description : "") +
                    (o.Fields is null ? "" : "\n" + string.Join(" · ", o.Fields.Select(f => f.Key + ": " + f.Value))) +
                    (related.Count > 0 ? "\nСвязано: " + string.Join(", ", related) : "");
                if (o.TrackingMode == "manual")
                {
                    var box = new CheckBox { Content = caption, IsChecked = _done.Contains(key), Foreground = Brushes.White };
                    box.Click += (_, _) => Save(box, key);
                    items.Children.Add(box);
                }
                else
                {
                    items.Children.Add(new TextBlock { Text = caption, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
                    items.Children.Add(_status[key] = new TextBlock { Foreground = Brushes.LightGreen });
                }
            }
            _body.Children.Add(new Expander { Header = section.Title, Content = items, Foreground = Brushes.White, IsExpanded = true });
        }
        Publish();
        if (p.SteamAppId is not null) _ = Steam.InitializeAsync();
    }

    private void Save(CheckBox box, string key)
    {
        var next = new HashSet<string>(_done);
        if (box.IsChecked == true) next.Add(key); else next.Remove(key);
        try
        {
            Directory.CreateDirectory(_context.UserDataDirectory);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(next));
            File.Move(FileName + ".tmp", FileName, true);
            _done = next;
            _error.Text = "";
            Publish();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _error.Text = ex.Message; box.IsChecked = _done.Contains(key); }
    }

    private void Publish()
    {
        var objects = new Dictionary<GameObjectKey,GameObjectStatus>();
        foreach (var o in _context.Project.Catalog.Objects)
        {
            string key = GameProject.Key(o);
            bool? done = o.TrackingMode == "manual" ? _done.Contains(key) : o.Kind == "achievement" && Steam.IsSignedIn
                ? Steam.Achievements.FirstOrDefault(a => string.Equals(a.Definition.Id, o.ObjectId, StringComparison.OrdinalIgnoreCase))?.ConfirmedUnlock : null;
            var status = done switch { true => GameObjectStatus.Completed, false => GameObjectStatus.Available, null => GameObjectStatus.Unknown };
            objects[new(o.Kind, o.ObjectId)] = status;
            if (_status.TryGetValue(key, out var label)) label.Text = GameStatsTracker.Maps.Core.MarkerState.Text(status);
        }
        _context.States.Publish(GameStateSnapshot.Create(id, "default", "Ручные отметки и Steam", StatisticsAvailability.Ready, "", objects)
            with { CatalogVersion = _context.Project.Catalog.Version });
    }

    public void ShowAchievements() => GameNavigation.For(Page).Open("achievements");
    public void Dispose()
    {
        _map?.Close(); _achievements?.Close();
        if (Steam is not null) { Steam.AchievementsChanged -= Publish; Steam.Dispose(); }
    }
}
