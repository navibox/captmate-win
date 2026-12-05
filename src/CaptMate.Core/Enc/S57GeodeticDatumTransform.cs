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
        if (1d + scalePartsPerMillion * 1e-6 <= 0)
            throw new ArgumentOutOfRangeException(nameof(scalePartsPerMillion),
                "Helmert scale factor must remain positive.");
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

    public GeoPosition TransformToWgs84(GeoPosition source) =>
        TransformToWgs84(new S57GeodeticPosition(source, 0d)).Position;

    public S57GeodeticPosition TransformToWgs84(S57GeodeticPosition source)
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

    /// <summary>
    /// Applies the exact algebraic inverse of this transform's first-order
    /// position-vector Helmert matrix, converting WGS 84 coordinates back to
    /// the declared source ellipsoid.
    /// </summary>
    public GeoPosition TransformFromWgs84(GeoPosition target) =>
        TransformFromWgs84(new S57GeodeticPosition(target, 0d)).Position;

    public S57GeodeticPosition TransformFromWgs84(S57GeodeticPosition target)
    {
        var (targetX, targetY, targetZ) = ToCartesian(
            target, S57ReferenceEllipsoid.Wgs84);
        var scale = 1d + ScalePartsPerMillion * 1e-6;
        var x = (targetX - TranslationXMeters) / scale;
        var y = (targetY - TranslationYMeters) / scale;
        var z = (targetZ - TranslationZMeters) / scale;

        var rx = RotationXArcSeconds * ArcSecondsToRadians;
        var ry = RotationYArcSeconds * ArcSecondsToRadians;
        var rz = RotationZArcSeconds * ArcSecondsToRadians;

        // Invert the same small-angle position-vector matrix used by
        // TransformToWgs84 rather than merely negating its parameters.
        var a11 = 1d;
        var a12 = -rz;
        var a13 = ry;
        var a21 = rz;
        var a22 = 1d;
        var a23 = -rx;
        var a31 = -ry;
        var a32 = rx;
        var a33 = 1d;
        var determinant =
            a11 * (a22 * a33 - a23 * a32) -
            a12 * (a21 * a33 - a23 * a31) +
            a13 * (a21 * a32 - a22 * a31);
        if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-15)
            throw new Iso8211Exception("Helmert rotation matrix is singular.");

        var sourceX = ((a22 * a33 - a23 * a32) * x +
            (a13 * a32 - a12 * a33) * y +
            (a12 * a23 - a13 * a22) * z) / determinant;
        var sourceY = ((a23 * a31 - a21 * a33) * x +
            (a11 * a33 - a13 * a31) * y +
            (a13 * a21 - a11 * a23) * z) / determinant;
        var sourceZ = ((a21 * a32 - a22 * a31) * x +
            (a12 * a31 - a11 * a32) * y +
            (a11 * a22 - a12 * a21) * z) / determinant;

        return FromCartesian(sourceX, sourceY, sourceZ, SourceEllipsoid);
    }

    private static (double X, double Y, double Z) ToCartesian(
        S57GeodeticPosition position, S57ReferenceEllipsoid ellipsoid)
    {
        var a = ellipsoid.SemiMajorAxisMeters;
        var flattening = 1d / ellipsoid.InverseFlattening;
        var eccentricitySquared = flattening * (2d - flattening);
        var latitude = DegreesToRadians(position.Position.LatitudeDegrees);
        var longitude = DegreesToRadians(position.Position.LongitudeDegrees);
        var sinLatitude = Math.Sin(latitude);
        var cosLatitude = Math.Cos(latitude);
        var primeVertical = a / Math.Sqrt(1d - eccentricitySquared * sinLatitude * sinLatitude);
        var height = position.EllipsoidalHeightMeters;
        return ((primeVertical + height) * cosLatitude * Math.Cos(longitude),
            (primeVertical + height) * cosLatitude * Math.Sin(longitude),
            (primeVertical * (1d - eccentricitySquared) + height) * sinLatitude);
    }

    private static S57GeodeticPosition FromCartesian(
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
            var flatteningAtPole = 1d / ellipsoid.InverseFlattening;
            var polarRadius = a * (1d - flatteningAtPole);
            return new S57GeodeticPosition(
                new GeoPosition(Math.CopySign(90d, z), 0d),
                Math.Abs(z) - polarRadius);
        }

        var latitude = Math.Atan2(z, horizontalRadius * (1d - eccentricitySquared));
        var converged = false;
        var ellipsoidalHeight = 0d;
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var sinLatitude = Math.Sin(latitude);
            var primeVertical = a / Math.Sqrt(1d - eccentricitySquared * sinLatitude * sinLatitude);
            ellipsoidalHeight = horizontalRadius / Math.Cos(latitude) - primeVertical;
            var denominator = horizontalRadius *
                (1d - eccentricitySquared * primeVertical / (primeVertical + ellipsoidalHeight));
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
        var sinFinalLatitude = Math.Sin(latitude);
        var finalPrimeVertical = a /
            Math.Sqrt(1d - eccentricitySquared * sinFinalLatitude * sinFinalLatitude);
        ellipsoidalHeight = horizontalRadius / Math.Cos(latitude) - finalPrimeVertical;
        if (!double.IsFinite(ellipsoidalHeight))
            throw new Iso8211Exception("Geocentric-to-geodetic conversion produced a non-finite ellipsoidal height.");
        return new S57GeodeticPosition(
            new GeoPosition(latitudeDegrees, longitudeDegrees), ellipsoidalHeight);
    }

    private static double DegreesToRadians(double value) => value * Math.PI / 180d;
    private static double RadiansToDegrees(double value) => value * 180d / Math.PI;
}


/// <summary>
/// Geodetic coordinate with ellipsoidal height in metres. Height is retained
/// so forward/inverse datum transformations remain reversible in 3D.
/// </summary>
public readonly record struct S57GeodeticPosition
{
    public S57GeodeticPosition(GeoPosition position, double ellipsoidalHeightMeters)
    {
        if (!double.IsFinite(ellipsoidalHeightMeters))
            throw new ArgumentOutOfRangeException(nameof(ellipsoidalHeightMeters));
        Position = position;
        EllipsoidalHeightMeters = ellipsoidalHeightMeters;
    }

    public GeoPosition Position { get; }
    public double EllipsoidalHeightMeters { get; }
}
