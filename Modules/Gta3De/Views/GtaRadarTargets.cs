using System.Collections.Generic;
using System.Numerics;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop.Views;

public enum GtaRadarMode { Packages, Jumps, OffRoad, Toys, Rampages, All }

public static class GtaRadarTargets
{
    // DE 1.113 USJ: centres of the entry tests, indexed by FLAG_USJ, not by script order.
    // 2D triggers have no fixed elevation; use horizontal distance for those.
    private static readonly (float X, float Y, float? Z)[] Jumps =
    [
        (940.375f,-933.6875f,null), (1168.9375f,-1156.875f,null), (789.6875f,-572.25f,null), (470.6875f,-918.375f,19.8125f),
        (1231.8125f,-1129.8125f,null), (1136.5625f,-976.8125f,null), (1375.75f,-952.125f,null), (-1182.4375f,22.1875f,74),
        (-1160.5625f,105.9375f,73.5f), (991.6875f,-470.375f,19.75f), (793.125f,-929.9375f,42.125f), (157.5625f,-998.1875f,30.375f),
        (271.125f,-607,null), (320.1875f,-896.3125f,null), (-994.75f,253.5625f,null), (-699,-172.25f,null),
        (-1100.5f,-847.4375f,null), (-1375.75f,-848.625f,null), (-1379.8125f,-625.0625f,null), (-1177.375f,-569.875f,null)
    ];

    // RC Toyz uses the published mission IDs. Casino is rc-3 and Rumpo rc-4.
    // MAIN 00F5 (RC), 0056 (off-road rectangles) and 00E3 (Mayhem).
    private static readonly (string Id, float X, float Y, float? Z)[] Vehicles =
    [
        ("rc-1", 1014, -120, 5), ("rc-2", 1158, -309, 23), ("rc-3", 366, -1312, 26), ("rc-4", -636, 65, 19),
        ("offroad-1", 1305, -647, null), ("offroad-2", 63, -590, null), ("offroad-3", -220, 265, null), ("mayhem", 264.25f, -572.75f, null)
    ];

    // RAMPAGE: the game swaps the active pickup on failure. Only one point per mission.
    private static readonly (Vector3 Initial, Vector3 Alternate)[] Rampages =
    [
        (new(958,-431,14.5f),new(987.5625f,-907.25f,15.25f)),
        (new(1076.875f,-859.875f,15.1875f),new(982.375f,-1009.375f,14.875f)),
        (new(1312.25f,-315.6875f,42.5625f),new(1209.5f,-380.0625f,25.5f)),
        (new(883.25f,-806.1875f,15),new(1253.875f,-572.875f,12.5f)),
        (new(1274.6875f,-742.6875f,15),new(1179.1875f,-566,27.25f)),
        (new(1195.25f,-497.875f,39.25f),new(1124.5625f,-816.75f,26.5f)),
        (new(204.0625f,-1237.375f,45.0625f),new(440.25f,-1391.1875f,44.1875f)),
        (new(-22.0625f,-1526.875f,26.0625f),new(-22.6875f,-1116.6875f,26.0625f)),
        (new(8,-910,26.5f),new(134.1875f,-552.75f,26)),
        (new(181.0625f,-338.1875f,16.5f),new(434.25f,-147.75f,20.875f)),
        (new(-57.5f,-1070.75f,26.25f),new(-101.375f,-1386.75f,26.25f)),
        (new(392.875f,-795.375f,31.25f),new(374.375f,-609.375f,26.6875f)),
        (new(-41.5625f,-451.75f,16.5625f),new(176.75f,-360.0625f,16.1875f)),
        (new(-585.375f,284.6875f,64),new(-1149.1875f,160.5f,58.875f)),
        (new(-560.25f,-23.5625f,9.25f),new(-632.0625f,-413.75f,18)),
        (new(-867,-145.375f,49.75f),new(-939,-303.25f,33.5625f)),
        (new(-705.875f,-617.5f,16.375f),new(-1181.875f,-264.75f,46)),
        (new(-987.6875f,-206.0625f,33.5625f),new(-1080.1875f,208.375f,3.6875f)),
        (new(-1186.25f,41,68.75f),new(-1170.1875f,-42.1875f,59.1875f)),
        (new(-431.5625f,110.875f,15.5625f),new(-798.375f,126,29))
    ];

    public static GtaRadarMode Category(string id) => id switch
    {
        _ when id.StartsWith("jump-") => GtaRadarMode.Jumps,
        _ when id.StartsWith("rampage-") => GtaRadarMode.Rampages,
        _ when id.StartsWith("rc-") => GtaRadarMode.Toys,
        _ when id.StartsWith("offroad-") || id == "mayhem" => GtaRadarMode.OffRoad,
        _ => GtaRadarMode.Packages
    };

    public static IEnumerable<RadarTarget> Points(float playerHeight, int alternates)
    {
        for (int i = 0; i < Jumps.Length; i++)
        {
            var p = Jumps[i];
            yield return new($"jump-{i+1}", new(p.X, p.Y, p.Z ?? playerHeight));
        }
        foreach (var vehicle in Vehicles) yield return new(vehicle.Id, new(vehicle.X, vehicle.Y, vehicle.Z ?? playerHeight));
        for (int i = 0; i < Rampages.Length; i++)
            yield return new($"rampage-{i+1}", (alternates & (1 << i)) == 0 ? Rampages[i].Initial : Rampages[i].Alternate);
    }

    public static string Title(GtaRadarMode mode, bool en) => mode switch
    {
        GtaRadarMode.Jumps => en ? "Stunt jumps" : "Уникальные прыжки",
        GtaRadarMode.Toys => "RC Toyz",
        GtaRadarMode.OffRoad => "Off-road",
        GtaRadarMode.Rampages => en ? "Rampages" : "Ярость",
        GtaRadarMode.All => en ? "All categories" : "Все категории",
        _ => en ? "Hidden packages" : "Скрытые пакеты"
    };

    public static string Caption(string id, bool en)
    {
        string n = id[(id.LastIndexOf('-')+1)..];
        return Category(id) switch
        {
            GtaRadarMode.Jumps => (en ? "Jump" : "Прыжок") + " №" + n,
            GtaRadarMode.Toys => "RC Toyz №" + n,
            GtaRadarMode.OffRoad => "Off-road №" + (id == "mayhem" ? "4" : n),
            GtaRadarMode.Rampages => (en ? "Rampage" : "Ярость") + " №" + n,
            _ => (en ? "Package" : "Пакет") + " №" + id
        };
    }
}
