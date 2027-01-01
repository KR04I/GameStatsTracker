using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace GameStatsTracker.Desktop.Views;

// The indicator grows inside the track. Anchor the gradient to the track, so a short fill stays turquoise.
public sealed class AchievementGradient : IValueConverter
{
    public static AchievementGradient Instance { get; } = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
        EndPoint = new RelativePoint(value is double width && width > 0 ? width : 1, 0, RelativeUnit.Absolute),
        GradientStops = new GradientStops
        {
            new(Color.Parse("#00B3C2"), 0),
            new(Color.Parse("#003DC7"), 1)
        }
    };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
