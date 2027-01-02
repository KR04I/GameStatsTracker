using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameStatsTracker.Core;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Runtime;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

public sealed record GtaRadarFrame(Gta3DePlayer Player, GameRadar Radar, int Collected, int? Jumps, int? Toys)
{
    public GtaRadarMode Mode { get; init; }
    public int Total { get; init; } = 100;
    public bool Incomplete { get; init; }
    public static GtaRadarFrame Create(Gta3DePlayer player, Gta3DeHiddenPackageSnapshot packages, MissionSnapshot? missions,
        GtaRadarMode mode = GtaRadarMode.Packages)
    {
        int? Count(string prefix, int expected)
        {
            var rows = missions?.Missions.Where(m => m.Definition.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            return rows?.Length == expected && rows.All(m => m.IsCompleted.HasValue) ? rows.Count(m => m.IsCompleted == true) : null;
        }
        var targets = new System.Collections.Generic.List<RadarTarget>();
        int done = 0, total = 0;
        bool unknown = false;
        if (mode is GtaRadarMode.Packages or GtaRadarMode.All)
        {
            done = packages.CollectedCount;
            total = packages.TotalCount;
            targets.AddRange(packages.Packages.Where(p => !p.IsCollected).Select(p =>
                new RadarTarget(p.Number.ToString(CultureInfo.InvariantCulture), new(p.X, p.Y, p.Z))));
        }
        if (mode != GtaRadarMode.Packages)
        {
            var states = missions?.Missions.ToDictionary(m => m.Definition.Id, m => m.IsCompleted);
            foreach (var point in GtaRadarTargets.Points(player.Position.Z, missions?.AlternateRampages ?? 0))
            {
                if (mode != GtaRadarMode.All && GtaRadarTargets.Category(point.Id) != mode) continue;
                total++;
                if (states == null || !states.TryGetValue(point.Id, out bool? complete) || !complete.HasValue) unknown = true;
                else if (complete.Value) done++;
                else targets.Add(point);
            }
        }
        return new(player, GameRadar.Locate(player.Position, targets), done, Count("jump-", 20), Count("rc-", 4))
            { Mode = mode, Total = total, Incomplete = unknown };
    }
}

public sealed class GtaRadar : Control
{
    public static readonly PixelSize HudSize = new(250, 316);
    public GtaRadarFrame? Frame { get; set; }
    public GtaRadarMode Mode { get; set; }
    public bool ShowCounters { get; set; } = true;
    public GtaRadar() { Width = HudSize.Width; Height = HudSize.Height; }
    public override void Render(DrawingContext context) => Draw(context);

    private static readonly IBrush Panel = Brush.Parse("#E3101924");
    private static readonly IBrush Face = Brush.Parse("#E40C2630");
    private static readonly IBrush Accent = Brush.Parse("#52EFEB");
    private static readonly IBrush Muted = Brush.Parse("#BECFDD");
    private static readonly IBrush Dot = Brush.Parse("#91AFC9");
    private static readonly Pen GridPen = new(Brush.Parse("#385A69"), 1);
    private static readonly Pen Rim = new(Brush.Parse("#68949F"), 1.5);
    private static readonly Pen Beam = new(Accent, 2.5);
    private static readonly Pen Heading = new(Brushes.White, 3);

    public void Draw(DrawingContext dc)
    {
        bool en = TrackerLanguage.Code == "en";
        void Label(string text, double y, double font, IBrush color, double x = 125, double align = 0.5)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), font, color);
            dc.DrawText(formatted, new Point(x - formatted.Width * align, y));
        }
        dc.DrawRectangle(Panel, null, new Rect(0, 0, 250, ShowCounters ? 316 : 280), 16, 16);
        Label(GtaRadarTargets.Title(Frame?.Mode ?? Mode, en), 11, 14, Brushes.White, 15, 0);
        if (Frame is { } f) Label($"{(f.Incomplete ? "—" : f.Collected.ToString())}/{f.Total}", 11, 14, Accent, 235, 1);
        var center = new Point(125, 133);
        const float radius = 80;
        dc.DrawEllipse(Face, Rim, center, radius, radius);
        dc.DrawEllipse(null, GridPen, center, radius / 2, radius / 2);
        dc.DrawLine(GridPen, new Point(45, 133), new Point(205, 133));
        dc.DrawLine(GridPen, new Point(125, 53), new Point(125, 213));
        Label(en ? "N" : "С", 34, 13, Accent);
        Label(en ? "W" : "З", 124, 12, Muted, 31);
        Label(en ? "E" : "В", 124, 12, Muted, 219);
        string unit = en ? "m" : "м";
        if (Frame is not { } frame)
        {
            Label(en ? "Waiting for game data" : "Ожидание данных игры", 232, 15, Muted);
            return;
        }
        var radar = frame.Radar;
        Point At(Vector2 v) => new(center.X + v.X, center.Y + v.Y);
        void Arrow(Vector2 direction, float length, float wing, Pen pen)
        {
            var tip = direction * length;
            var side = new Vector2(-direction.Y, direction.X) * (wing * 0.64f);
            var back = tip - direction * wing;
            dc.DrawLine(pen, At(tip), At(back + side));
            dc.DrawLine(pen, At(tip), At(back - side));
        }
        foreach (var contact in radar.Contacts.Skip(1))
        {
            var offset = contact.ScreenOffset * (radius / radar.Radius);
            if (offset.Length() <= radius) dc.DrawEllipse(Dot, null, At(offset), 3, 3);
        }
        if (radar.Nearest is { } target)
        {
            float distance = target.ScreenOffset.Length();
            float length = Math.Min(radius - 3, distance * radius / radar.Radius);
            if (distance > 0.25f)
            {
                var direction = target.ScreenOffset / distance;
                float tip = Math.Clamp(length, 30, radius - 3);
                dc.DrawLine(Beam, At(direction * 10), At(direction * tip));
                Arrow(direction, tip, 8, Beam);
            }
            if (distance <= radar.Radius)
            {
                var point = At(target.ScreenOffset * (radius / radar.Radius));
                dc.DrawEllipse(Accent, null, point, 4, 4);
                dc.DrawEllipse(null, new Pen(Accent, 1.5), point, 7, 7);
            }
            Label($"{radar.Radius:0} {unit}", 196, 11, Muted, 236, 1);
            string title = GtaRadarTargets.Caption(target.Id, en);
            Label($"{title}  ·  {target.Distance:0} {unit}", 221, 16, Accent);
            float dh = target.Delta.Z;
            string elevation = Math.Abs(dh) < 2 ? (en ? "Same level" : "На вашем уровне") :
                (dh > 0 ? (en ? "↑ Above" : "↑ Выше") : (en ? "↓ Below" : "↓ Ниже")) + $" · {Math.Abs(dh):0} {unit}";
            if (GtaRadarTargets.Category(target.Id) is GtaRadarMode.Jumps or GtaRadarMode.OffRoad or GtaRadarMode.Toys)
                elevation = GtaRadarTargets.Category(target.Id) == GtaRadarMode.Jumps ? (en ? "Jump start" : "Начало прыжка") : (en ? "Mission start" : "Начало задания");
            Label(elevation, 248, 14, Brushes.White);
        }
        else if (frame.Incomplete) Label(en ? "Waiting for mission data" : "Ожидание данных миссий", 233, 15, Muted);
        else Label(en ? "All goals completed" : "Все цели выполнены", 233, 16, Accent);
        dc.DrawEllipse(Panel, null, center, 10, 10);
        Arrow(new Vector2(frame.Player.Forward.X, -frame.Player.Forward.Y), 8, 13, Heading);
        if (!ShowCounters) return;
        dc.DrawLine(GridPen, new Point(15, 278), new Point(235, 278));
        string jumps = en ? "Jumps" : "Прыжки";
        Label($"{jumps} {frame.Jumps?.ToString() ?? "—"}/20", 287, 13, Muted, 15, 0);
        Label($"RC Toyz {frame.Toys?.ToString() ?? "—"}/4", 287, 13, Muted, 235, 1);
    }
}
