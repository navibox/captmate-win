namespace CaptMate.Core.Geo;

public static class NavigationMath
{
    private const double EarthMeanRadiusMeters = 6_371_008.8;
    private const double MetersPerNauticalMile = 1_852.0;

    public static double NormalizeBearing(double degrees)
    {
        if (!double.IsFinite(degrees))
            throw new ArgumentOutOfRangeException(nameof(degrees));

        var normalized = degrees % 360.0;
        return normalized < 0 ? normalized + 360.0 : normalized;
    }

    public static double DistanceMeters(GeoPosition from, GeoPosition to)
    {
        var lat1 = DegreesToRadians(from.LatitudeDegrees);
        var lat2 = DegreesToRadians(to.LatitudeDegrees);
        var deltaLat = lat2 - lat1;
        var deltaLon = DegreesToRadians(to.LongitudeDegrees - from.LongitudeDegrees);

        var a = Math.Pow(Math.Sin(deltaLat / 2), 2) +
                Math.Cos(lat1) * Math.Cos(lat2) *
                Math.Pow(Math.Sin(deltaLon / 2), 2);
        var centralAngle = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0, 1 - a)));
        return EarthMeanRadiusMeters * centralAngle;
    }

    public static double DistanceNauticalMiles(GeoPosition from, GeoPosition to) =>
        DistanceMeters(from, to) / MetersPerNauticalMile;

    /// <summary>Returns the WGS-84 great-circle destination for a true bearing and distance.</summary>
    public static GeoPosition Destination(
        GeoPosition origin,
        double bearingTrueDegrees,
        double distanceNauticalMiles)
    {
        if (!double.IsFinite(origin.LatitudeDegrees) || origin.LatitudeDegrees is < -90 or > 90 ||
            !double.IsFinite(origin.LongitudeDegrees) || origin.LongitudeDegrees is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(origin), "Origin must be a valid WGS-84 position.");
        if (!double.IsFinite(distanceNauticalMiles) || distanceNauticalMiles < 0)
            throw new ArgumentOutOfRangeException(nameof(distanceNauticalMiles));
        var bearing = DegreesToRadians(NormalizeBearing(bearingTrueDegrees));
        var angularDistance = distanceNauticalMiles * MetersPerNauticalMile / EarthMeanRadiusMeters;
        var latitude1 = DegreesToRadians(origin.LatitudeDegrees);
        var longitude1 = DegreesToRadians(origin.LongitudeDegrees);
        var sinLatitude2 = Math.Sin(latitude1) * Math.Cos(angularDistance) +
                           Math.Cos(latitude1) * Math.Sin(angularDistance) * Math.Cos(bearing);
        var latitude2 = Math.Asin(Math.Clamp(sinLatitude2, -1, 1));
        var longitude2 = longitude1 + Math.Atan2(
            Math.Sin(bearing) * Math.Sin(angularDistance) * Math.Cos(latitude1),
            Math.Cos(angularDistance) - Math.Sin(latitude1) * Math.Sin(latitude2));
        var longitudeDegrees = (RadiansToDegrees(longitude2) + 540) % 360 - 180;
        return new GeoPosition(RadiansToDegrees(latitude2), longitudeDegrees);
    }

    /// <summary>
    /// Signed cross-track distance from the great-circle leg. Positive values
    /// indicate a position to starboard of the leg's initial course.
    /// </summary>
    public static double CrossTrackErrorNauticalMiles(
        GeoPosition legStart, GeoPosition legEnd, GeoPosition position)
    {
        var legLength = DistanceMeters(legStart, legEnd) / EarthMeanRadiusMeters;
        if (legLength < 1e-12) return 0;
        var startToPosition = DistanceMeters(legStart, position) / EarthMeanRadiusMeters;
        var course = DegreesToRadians(InitialBearingDegrees(legStart, legEnd));
        var bearingToPosition = DegreesToRadians(InitialBearingDegrees(legStart, position));
        var angularError = Math.Asin(Math.Clamp(
            Math.Sin(startToPosition) * Math.Sin(bearingToPosition - course), -1, 1));
        return angularError * EarthMeanRadiusMeters / MetersPerNauticalMile;
    }

    public static double AlongTrackDistanceNauticalMiles(
        GeoPosition legStart, GeoPosition legEnd, GeoPosition position)
    {
        var legLength = DistanceMeters(legStart, legEnd) / EarthMeanRadiusMeters;
        if (legLength < 1e-12) return 0;
        var startToPosition = DistanceMeters(legStart, position) / EarthMeanRadiusMeters;
        var course = DegreesToRadians(InitialBearingDegrees(legStart, legEnd));
        var bearingToPosition = DegreesToRadians(InitialBearingDegrees(legStart, position));
        var alongTrack = Math.Atan2(
            Math.Sin(startToPosition) * Math.Cos(bearingToPosition - course),
            Math.Cos(startToPosition));
        return alongTrack * EarthMeanRadiusMeters / MetersPerNauticalMile;
    }

    public static double InitialBearingDegrees(GeoPosition from, GeoPosition to)
    {
        var lat1 = DegreesToRadians(from.LatitudeDegrees);
        var lat2 = DegreesToRadians(to.LatitudeDegrees);
        var deltaLon = DegreesToRadians(to.LongitudeDegrees - from.LongitudeDegrees);

        var y = Math.Sin(deltaLon) * Math.Cos(lat2);
        var x = Math.Cos(lat1) * Math.Sin(lat2) -
                Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(deltaLon);

        if (Math.Abs(x) < 1e-15 && Math.Abs(y) < 1e-15)
            return 0; // Coincident or numerically indeterminate points.

        return NormalizeBearing(RadiansToDegrees(Math.Atan2(y, x)));
    }

    public static double KnotsToMetersPerSecond(double knots) =>
        RequireFinite(knots, nameof(knots)) * 0.5144444444444445;

    public static double MetersPerSecondToKnots(double metersPerSecond) =>
        RequireFinite(metersPerSecond, nameof(metersPerSecond)) / 0.5144444444444445;

    public static double KnotsToKilometersPerHour(double knots) =>
        RequireFinite(knots, nameof(knots)) * 1.852;

    public static double KilometersPerHourToKnots(double kilometersPerHour) =>
        RequireFinite(kilometersPerHour, nameof(kilometersPerHour)) / 1.852;

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
    private static double RadiansToDegrees(double radians) => radians * 180.0 / Math.PI;

    private static double RequireFinite(double value, string name) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(name);
}
