using CaptMate.Core.Geo;

namespace CaptMate.Core.Charts;

/// <summary>
/// Current chart camera state. Width and height are logical viewport pixels;
/// zoom may be fractional for smooth zooming between integer tile levels.
/// </summary>
public sealed record ChartViewport
{
    public ChartViewport(GeoPosition center, double zoom, double width, double height)
    {
        if (!double.IsFinite(zoom) || zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
            throw new ArgumentOutOfRangeException(nameof(zoom));
        if (!double.IsFinite(width) || width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (!double.IsFinite(height) || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        Center = center;
        Zoom = zoom;
        Width = width;
        Height = height;
    }

    public GeoPosition Center { get; }
    public double Zoom { get; }
    public double Width { get; }
    public double Height { get; }

    public MapPoint TopLeft
    {
        get
        {
            var centerPixel = WebMercatorProjection.Project(Center, Zoom);
            return new MapPoint(centerPixel.X - Width / 2, centerPixel.Y - Height / 2);
        }
    }

    public GeoPosition ScreenToPosition(double screenX, double screenY)
    {
        if (!double.IsFinite(screenX) || !double.IsFinite(screenY))
            throw new ArgumentOutOfRangeException(nameof(screenX), "Screen coordinates must be finite.");
        var topLeft = TopLeft;
        return WebMercatorProjection.Unproject(
            new MapPoint(topLeft.X + screenX, topLeft.Y + screenY), Zoom);
    }
}
