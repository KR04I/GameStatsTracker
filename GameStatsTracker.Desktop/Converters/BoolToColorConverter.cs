using Avalonia.Data.Converters;
using Avalonia.Media;
using System;
using System.Globalization;

namespace GameStatsTracker.Desktop.Converters;

public class BoolToColorConverter : IValueConverter
{
    public static readonly BoolToColorConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool isCollected && isCollected)
        {
            return new SolidColorBrush(Color.Parse("#2D4A3E")); // Зеленоватый для собранных
        }
        return new SolidColorBrush(Color.Parse("#242A34")); // Серый для несобранных
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
