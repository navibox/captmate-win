namespace CaptMate.Core.S57;

public readonly record struct GeoBounds(double MinLongitude, double MinLatitude, double MaxLongitude, double MaxLatitude)
{
    public static GeoBounds FromPoints(IEnumerable<GeoCoordinate> points)
    {
        var array = points.ToArray();
        if (array.Length == 0) return new GeoBounds(-180, -85, 180, 85);
        return new GeoBounds(array.Min(p => p.Longitude), array.Min(p => p.Latitude),
            array.Max(p => p.Longitude), array.Max(p => p.Latitude));
    }

    public bool Contains(GeoCoordinate point) =>
        point.Longitude >= MinLongitude && point.Longitude <= MaxLongitude &&
        point.Latitude >= MinLatitude && point.Latitude <= MaxLatitude;
}
