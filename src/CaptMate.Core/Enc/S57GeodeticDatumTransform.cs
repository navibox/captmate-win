using CaptMate.Core.Geo;

namespace CaptMate.Core.Enc;

/// <summary>
/// Explicit seven-parameter position-vector Helmert transform from a source
/// geodetic datum into WGS 84. Parameters must come from an authoritative
/// datum definition; this type deliberately does not infer them from DSPM codes.
/// Rotations are arc-seconds and scale is parts per million.
/// </summary>
public sealed record S57GeodeticDatumTransform
{
    private const double ArcSecondsToRadians = Math.PI / (180d * 3600d);

    public S57GeodeticDatumTransform(
        S57ReferenceEllipsoid sourceEllipsoid,
        double translationXMeters,
        double translationYMeters,
        double translationZMeters,
        double rotationXArcSeconds,
        double rotationYArcSeconds,
        double rotationZArcSeconds,
        double scalePartsPerMillion)
    {
        ArgumentNullException.ThrowIfNull(sourceEllipsoid);
        var values = new[] { translationXMeters, translationYMeters, translationZMeters,
            rotationXArcSeconds, rotationYArcSeconds, rotationZArcSeconds, scalePartsPerMillion };
        if (values.Any(value => !double.IsFinite(value)))
            throw new ArgumentOutOfRangeException(nameof(translationXMeters),
                "Helmert parameters must all be finite.");
        SourceEllipsoid = sourceEllipsoid;
        TranslationXMeters = translationXMeters;
        TranslationYMeters = translationYMeters;
        TranslationZMeters = translationZMeters;
        RotationXArcSeconds = rotationXArcSeconds;
        RotationYArcSeconds = rotationYArcSeconds;
        RotationZArcSeconds = rotationZArcSeconds;
        ScalePartsPerMillion = scalePartsPerMillion;
    }

    public S57ReferenceEllipsoid SourceEllipsoid { get; }
    public double TranslationXMeters { get; }
    public double TranslationYMeters { get; }
    public double TranslationZMeters { get; }
    public double RotationXArcSeconds { get; }
    public double RotationYArcSeconds { get; }
    public double RotationZArcSeconds { get; }
    public double ScalePartsPerMillion { get; }

    public GeoPosition TransformToWgs84(GeoPosition source)
    {
        var (x, y, z) = ToCartesian(source, SourceEllipsoid);
        var rx = RotationXArcSeconds * ArcSecondsToRadians;
        var ry = RotationYArcSeconds * ArcSecondsToRadians;
        var rz = RotationZArcSeconds * ArcSecondsToRadians;
        var scale = 1d + ScalePartsPerMillion * 1e-6;

        // Position-vector convention, first-order small-angle Helmert matrix.
        var targetX = TranslationXMeters + scale * (x - rz * y + ry * z);
        var targetY = TranslationYMeters + scale * (rz * x + y - rx * z);
        var targetZ = TranslationZMeters + scale * (-ry * x + rx * y + z);
        return FromCartesian(targetX, targetY, targetZ, S57ReferenceEllipsoid.Wgs84);
    }

    private static (double X, double Y, double Z) ToCartesian(
        GeoPosition position, S57ReferenceEllipsoid ellipsoid)
    {
        var a = ellipsoid.SemiMajorAxisMeters;
        var flattening = 1d / ellipsoid.InverseFlattening;
        var eccentricitySquared = flattening * (2d - flattening);
        var latitude = DegreesToRadians(position.LatitudeDegrees);
        var longitude = DegreesToRadians(position.LongitudeDegrees);
        var sinLatitude = Math.Sin(latitude);
        var cosLatitude = Math.Cos(latitude);
        var primeVertical = a / Math.Sqrt(1d - eccentricitySquared * sinLatitude * sinLatitude);
        return (primeVertical * cosLatitude * Math.Cos(longitude),
            primeVertical * cosLatitude * Math.Sin(longitude),
            primeVertical * (1d - eccentricitySquared) * sinLatitude);
    }

    private static GeoPosition FromCartesian(
        double x, double y, double z, S57ReferenceEllipsoid ellipsoid)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            throw new Iso8211Exception("Datum transformation produced non-finite geocentric coordinates.");
        var a = ellipsoid.SemiMajorAxisMeters;
        var flattening = 1d / ellipsoid.InverseFlattening;
        var eccentricitySquared = flattening * (2d - flattening);
        var longitude = Math.Atan2(y, x);
        var horizontalRadius = Math.Sqrt(x * x + y * y);
        if (horizontalRadius < 1e-9)
        {
            if (Math.Abs(z) < 1e-9)
                throw new Iso8211Exception("Datum transformation produced the geocentric origin.");
            return new GeoPosition(Math.CopySign(90d, z), 0d);
        }

        var latitude = Math.Atan2(z, horizontalRadius * (1d - eccentricitySquared));
        var converged = false;
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var sinLatitude = Math.Sin(latitude);
            var primeVertical = a / Math.Sqrt(1d - eccentricitySquared * sinLatitude * sinLatitude);
            var height = horizontalRadius / Math.Cos(latitude) - primeVertical;
            var denominator = horizontalRadius *
                (1d - eccentricitySquared * primeVertical / (primeVertical + height));
            var next = Math.Atan2(z, denominator);
            if (!double.IsFinite(next))
                break;
            if (Math.Abs(next - latitude) < 1e-13)
            {
                latitude = next;
                converged = true;
                break;
            }
            latitude = next;
        }
        if (!converged)
            throw new Iso8211Exception("Geocentric-to-geodetic conversion did not converge after datum transformation.");

        var latitudeDegrees = RadiansToDegrees(latitude);
        var longitudeDegrees = RadiansToDegrees(longitude);
        longitudeDegrees = (longitudeDegrees + 540d) % 360d - 180d;
        return new GeoPosition(latitudeDegrees, longitudeDegrees);
    }

    private static double DegreesToRadians(double value) => value * Math.PI / 180d;
    private static double RadiansToDegrees(double value) => value * 180d / Math.PI;
}
