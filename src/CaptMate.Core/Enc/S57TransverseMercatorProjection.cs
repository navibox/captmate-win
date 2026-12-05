using CaptMate.Core.Geo;

namespace CaptMate.Core.Enc;

/// <summary>
/// Explicit Transverse Mercator projection on a caller-selected ellipsoid.
/// All false origins and returned coordinates use the caller's declared
/// projected unit; the unit-to-metre factor is never inferred from DSPM.
/// This implementation uses the standard Krueger/Snyder series through A^6.
/// </summary>
public sealed class S57TransverseMercatorProjection
{
    private const double DegreesToRadians = Math.PI / 180d;
    private const double RadiansToDegrees = 180d / Math.PI;

    public S57TransverseMercatorProjection(
        S57ReferenceEllipsoid ellipsoid,
        double centralMeridianDegrees,
        double latitudeOfOriginDegrees,
        double scaleFactor,
        double falseEasting,
        double falseNorthing,
        double projectedUnitsPerMeter = 1d)
    {
        ArgumentNullException.ThrowIfNull(ellipsoid);
        if (!double.IsFinite(centralMeridianDegrees) || centralMeridianDegrees is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(centralMeridianDegrees));
        if (!double.IsFinite(latitudeOfOriginDegrees) ||
            latitudeOfOriginDegrees is <= -90 or >= 90)
            throw new ArgumentOutOfRangeException(nameof(latitudeOfOriginDegrees));
        if (!double.IsFinite(scaleFactor) || scaleFactor <= 0 || scaleFactor > 2)
            throw new ArgumentOutOfRangeException(nameof(scaleFactor));
        if (!double.IsFinite(falseEasting) || !double.IsFinite(falseNorthing))
            throw new ArgumentOutOfRangeException(nameof(falseEasting));
        if (!double.IsFinite(projectedUnitsPerMeter) ||
            projectedUnitsPerMeter <= 0 || projectedUnitsPerMeter > 1e9)
            throw new ArgumentOutOfRangeException(nameof(projectedUnitsPerMeter));

        Ellipsoid = ellipsoid;
        CentralMeridianDegrees = centralMeridianDegrees;
        LatitudeOfOriginDegrees = latitudeOfOriginDegrees;
        ScaleFactor = scaleFactor;
        FalseEasting = falseEasting;
        FalseNorthing = falseNorthing;
        ProjectedUnitsPerMeter = projectedUnitsPerMeter;

        var flattening = 1d / ellipsoid.InverseFlattening;
        EccentricitySquared = flattening * (2d - flattening);
        SecondEccentricitySquared = EccentricitySquared / (1d - EccentricitySquared);
        SemiMajorAxisInUnits = ellipsoid.SemiMajorAxisMeters * projectedUnitsPerMeter;
        OriginMeridionalArc = MeridionalArc(latitudeOfOriginDegrees * DegreesToRadians);
    }

    public S57ReferenceEllipsoid Ellipsoid { get; }
    public double CentralMeridianDegrees { get; }
    public double LatitudeOfOriginDegrees { get; }
    public double ScaleFactor { get; }
    public double FalseEasting { get; }
    public double FalseNorthing { get; }
    public double ProjectedUnitsPerMeter { get; }
    private double EccentricitySquared { get; }
    private double SecondEccentricitySquared { get; }
    private double SemiMajorAxisInUnits { get; }
    private double OriginMeridionalArc { get; }

    public S57ProjectedCoordinate Project(GeoPosition position)
    {
        var latitude = position.LatitudeDegrees * DegreesToRadians;
        var longitudeDifference = NormalizeLongitude(
            position.LongitudeDegrees - CentralMeridianDegrees) * DegreesToRadians;
        if (Math.Abs(position.LatitudeDegrees) >= 90 ||
            Math.Abs(longitudeDifference) > 3d * DegreesToRadians)
            throw new ArgumentOutOfRangeException(nameof(position),
                "Transverse Mercator input must be away from the poles and within 3 degrees of the central meridian for this truncated series.");

        var sin = Math.Sin(latitude);
        var cos = Math.Cos(latitude);
        var tan = Math.Tan(latitude);
        var n = SemiMajorAxisInUnits / Math.Sqrt(1d - EccentricitySquared * sin * sin);
        var t = tan * tan;
        var c = SecondEccentricitySquared * cos * cos;
        var a = cos * longitudeDifference;
        var a2 = a * a;
        var a3 = a2 * a;
        var a4 = a2 * a2;
        var a5 = a4 * a;
        var a6 = a3 * a3;

        var easting = FalseEasting + ScaleFactor * n *
            (a + (1d - t + c) * a3 / 6d +
             (5d - 18d * t + t * t + 72d * c - 58d * SecondEccentricitySquared) * a5 / 120d);
        var northing = FalseNorthing + ScaleFactor *
            (MeridionalArc(latitude) - OriginMeridionalArc + n * tan *
             (a2 / 2d + (5d - t + 9d * c + 4d * c * c) * a4 / 24d +
              (61d - 58d * t + t * t + 600d * c -
               330d * SecondEccentricitySquared) * a6 / 720d));
        if (!double.IsFinite(easting) || !double.IsFinite(northing))
            throw new Iso8211Exception("Transverse Mercator projection produced non-finite coordinates.");
        return new S57ProjectedCoordinate(easting, northing);
    }

    public GeoPosition Unproject(S57ProjectedCoordinate coordinate)
    {
        if (!double.IsFinite(coordinate.Easting) || !double.IsFinite(coordinate.Northing))
            throw new ArgumentOutOfRangeException(nameof(coordinate));
        var m = OriginMeridionalArc +
            (coordinate.Northing - FalseNorthing) / ScaleFactor;
        var mu = m / (SemiMajorAxisInUnits *
            (1d - EccentricitySquared / 4d -
             3d * EccentricitySquared * EccentricitySquared / 64d -
             5d * Math.Pow(EccentricitySquared, 3) / 256d));
        var e1 = (1d - Math.Sqrt(1d - EccentricitySquared)) /
            (1d + Math.Sqrt(1d - EccentricitySquared));
        var phi1 = mu +
            (3d * e1 / 2d - 27d * Math.Pow(e1, 3) / 32d) * Math.Sin(2d * mu) +
            (21d * e1 * e1 / 16d - 55d * Math.Pow(e1, 4) / 32d) * Math.Sin(4d * mu) +
            (151d * Math.Pow(e1, 3) / 96d) * Math.Sin(6d * mu) +
            (1097d * Math.Pow(e1, 4) / 512d) * Math.Sin(8d * mu);

        var sin = Math.Sin(phi1);
        var cos = Math.Cos(phi1);
        var tan = Math.Tan(phi1);
        var c1 = SecondEccentricitySquared * cos * cos;
        var t1 = tan * tan;
        var n1 = SemiMajorAxisInUnits /
            Math.Sqrt(1d - EccentricitySquared * sin * sin);
        var r1 = SemiMajorAxisInUnits * (1d - EccentricitySquared) /
            Math.Pow(1d - EccentricitySquared * sin * sin, 1.5d);
        var d = (coordinate.Easting - FalseEasting) / (n1 * ScaleFactor);
        var d2 = d * d;
        var d3 = d2 * d;
        var d4 = d2 * d2;
        var d5 = d4 * d;
        var d6 = d3 * d3;

        var latitude = phi1 - (n1 * tan / r1) *
            (d2 / 2d -
             (5d + 3d * t1 + 10d * c1 - 4d * c1 * c1 -
              9d * SecondEccentricitySquared) * d4 / 24d +
             (61d + 90d * t1 + 298d * c1 + 45d * t1 * t1 -
              252d * SecondEccentricitySquared - 3d * c1 * c1) * d6 / 720d);
        var longitude = (d - (1d + 2d * t1 + c1) * d3 / 6d +
            (5d - 2d * c1 + 28d * t1 - 3d * c1 * c1 +
             8d * SecondEccentricitySquared + 24d * t1 * t1) * d5 / 120d) / cos;

        var latitudeDegrees = latitude * RadiansToDegrees;
        var longitudeDegrees = NormalizeLongitude(
            CentralMeridianDegrees + longitude * RadiansToDegrees);
        if (!double.IsFinite(latitudeDegrees) || latitudeDegrees is < -90 or > 90)
            throw new Iso8211Exception("Inverse Transverse Mercator projection produced an invalid latitude.");
        return new GeoPosition(latitudeDegrees, longitudeDegrees);
    }

    private double MeridionalArc(double latitude)
    {
        var e2 = EccentricitySquared;
        var e4 = e2 * e2;
        var e6 = e4 * e2;
        return SemiMajorAxisInUnits *
            ((1d - e2 / 4d - 3d * e4 / 64d - 5d * e6 / 256d) * latitude -
             (3d * e2 / 8d + 3d * e4 / 32d + 45d * e6 / 1024d) * Math.Sin(2d * latitude) +
             (15d * e4 / 256d + 45d * e6 / 1024d) * Math.Sin(4d * latitude) -
             (35d * e6 / 3072d) * Math.Sin(6d * latitude));
    }

    private static double NormalizeLongitude(double longitude) =>
        (longitude + 540d) % 360d - 180d;
}

/// <summary>Projected easting/northing in the unit declared by the projection.</summary>
public readonly record struct S57ProjectedCoordinate(double Easting, double Northing);
