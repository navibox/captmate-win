namespace CaptMate.Core.Geo;

public readonly record struct GeoPosition
{
    public GeoPosition(double latitudeDegrees, double longitudeDegrees)
    {
        if (!double.IsFinite(latitudeDegrees) || latitudeDegrees is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(latitudeDegrees));
        if (!double.IsFinite(longitudeDegrees) || longitudeDegrees is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(longitudeDegrees));

        LatitudeDegrees = latitudeDegrees;
        LongitudeDegrees = longitudeDegrees;
    }

    public double LatitudeDegrees { get; }
    public double LongitudeDegrees { get; }
}
