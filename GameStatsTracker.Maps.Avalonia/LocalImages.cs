using Avalonia.Media.Imaging;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.Maps.Avalonia;

public static class LocalImages
{
    public static Bitmap Decode(byte[] data, int? thumbnailWidth = null)
    {
        var dimensions = ImageAsset.Validate(data);
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            if (thumbnailWidth is not { } edge || Math.Max(dimensions.Width, dimensions.Height) <= edge)
                return new Bitmap(stream);
            return dimensions.Width >= dimensions.Height ? Bitmap.DecodeToWidth(stream, edge) : Bitmap.DecodeToHeight(stream, edge);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("Не удалось декодировать локальное изображение.", ex);
        }
    }
}
