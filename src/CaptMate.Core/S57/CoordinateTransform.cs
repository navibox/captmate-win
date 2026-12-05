namespace CaptMate.Core.S57;

/// <summary>Transforms S-57 geographic coordinates to Web Mercator map coordinates.</summary>
public static class CoordinateTransform
{
    public const double EarthRadius = 6378137.0;
    private const double MaxLatitude = 85.0511287798066;

    public static (double X, double Y) ToWebMercator(GeoCoordinate coordinate)
    {
        var longitude = Math.Clamp(coordinate.Longitude, -180, 180);
        var latitude = Math.Clamp(coordinate.Latitude, -MaxLatitude, MaxLatitude);
        var x = EarthRadius * longitude * Math.PI / 180;
        var y = EarthRadius * Math.Log(Math.Tan(Math.PI / 4 + latitude * Math.PI / 360));
        return (x, y);
    }

    public static GeoCoordinate FromWebMercator(double x, double y)
    {
        var longitude = x / EarthRadius * 180 / Math.PI;
        var latitude = (2 * Math.Atan(Math.Exp(y / EarthRadius)) - Math.PI / 2) * 180 / Math.PI;
        return new GeoCoordinate(longitude, latitude);
    }
}
