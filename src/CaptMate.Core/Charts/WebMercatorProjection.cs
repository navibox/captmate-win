using CaptMate.Core.Geo;

namespace CaptMate.Core.Charts;

public readonly record struct MapPoint(double X, double Y);
public readonly record struct TileCoordinate(int Zoom, int X, int Y);

/// <summary>
/// Web Mercator projection helpers for XYZ-style raster/vector tile matrices.
/// Coordinates use a top-left origin and pixels at the requested zoom level.
/// </summary>
public static class WebMercatorProjection
{
    public const double MaximumLatitudeDegrees = 85.0511287798066;
    public const int MaximumTileZoom = 22;

    public static MapPoint Project(GeoPosition position, double zoom, int tileSize = 256)
    {
        ValidateZoom(zoom);
        ValidateTileSize(tileSize);

        var latitude = Math.Clamp(position.LatitudeDegrees,
            -MaximumLatitudeDegrees, MaximumLatitudeDegrees);
        var worldSize = tileSize * Math.Pow(2, zoom);
        var x = (position.LongitudeDegrees + 180.0) / 360.0 * worldSize;
        var sinLatitude = Math.Sin(latitude * Math.PI / 180.0);
        var y = (0.5 - Math.Log((1 + sinLatitude) / (1 - sinLatitude)) / (4 * Math.PI)) * worldSize;
        return new MapPoint(x, Math.Clamp(y, 0, worldSize));
    }

    public static GeoPosition Unproject(MapPoint point, double zoom, int tileSize = 256)
    {
        ValidateZoom(zoom);
        ValidateTileSize(tileSize);
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            throw new ArgumentOutOfRangeException(nameof(point), "Map pixel coordinates must be finite.");

        var worldSize = tileSize * Math.Pow(2, zoom);
        var x = ((point.X % worldSize) + worldSize) % worldSize;
        var y = Math.Clamp(point.Y, 0, worldSize);
        var longitude = x / worldSize * 360.0 - 180.0;
        var mercator = Math.PI * (1 - 2 * y / worldSize);
        var latitude = Math.Atan(Math.Sinh(mercator)) * 180.0 / Math.PI;
        return new GeoPosition(latitude, longitude);
    }

    public static TileCoordinate GetTile(GeoPosition position, int zoom, int tileSize = 256)
    {
        if (zoom is < 0 or > MaximumTileZoom)
            throw new ArgumentOutOfRangeException(nameof(zoom));
        ValidateTileSize(tileSize);

        var count = 1 << zoom;
        var pixel = Project(position, zoom, tileSize);
        var x = (int)Math.Floor(pixel.X / tileSize);
        var y = (int)Math.Floor(pixel.Y / tileSize);
        x = ((x % count) + count) % count;
        y = Math.Clamp(y, 0, count - 1);
        return new TileCoordinate(zoom, x, y);
    }

    private static void ValidateZoom(double zoom)
    {
        if (!double.IsFinite(zoom) || zoom is < 0 or > MaximumTileZoom)
            throw new ArgumentOutOfRangeException(nameof(zoom),
                $"Zoom must be between 0 and {MaximumTileZoom}.");
    }

    private static void ValidateTileSize(int tileSize)
    {
        if (tileSize is < 1 or > 4096)
            throw new ArgumentOutOfRangeException(nameof(tileSize));
    }
}
