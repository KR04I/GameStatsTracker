using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GameStatsTracker.SDK;

/// <summary>Targets and observer use the same metre-based, north-positive world coordinates.</summary>
public readonly record struct RadarTarget(string Id, Vector3 Position);
public readonly record struct RadarContact(string Id, Vector3 Delta)
{
    public float Distance => Delta.Length();
    public Vector2 ScreenOffset => new(Delta.X, -Delta.Y);
}

public sealed record GameRadar(RadarContact[] Contacts, float Radius)
{
    public RadarContact? Nearest => Contacts.Length == 0 ? null : Contacts[0];
    public static GameRadar Locate(Vector3 observer, IEnumerable<RadarTarget> remaining)
    {
        var contacts = remaining.Select(p => new RadarContact(p.Id, p.Position - observer))
            .Where(p => float.IsFinite(p.Distance)).OrderBy(p => p.Distance).ToArray();
        float range = contacts.Length == 0 ? 150 : Math.Clamp(MathF.Ceiling(contacts[0].Distance / 100) * 100, 150, 500);
        return new(contacts, range);
    }
}
