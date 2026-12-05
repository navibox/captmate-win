namespace CaptMate.Core.Mooring;

/// <summary>Geographic position in WGS-84 decimal degrees.</summary>
public readonly record struct GeoPosition(double Latitude, double Longitude);

/// <summary>Vessel reference-point offsets measured from the GNSS antenna.</summary>
public sealed record VesselGeometry(double LengthMetres, double BeamMetres,
    double AntennaForwardOfCentreMetres, double AntennaStarboardOfCentreMetres);

/// <summary>A straight berth face, directed from its start point to its end point.</summary>
public sealed record BerthFace(string Name, GeoPosition Start, GeoPosition End);

public sealed record MooringObservation(
    GeoPosition GnssPosition,
    DateTimeOffset Timestamp,
    double? HeadingTrueDegrees,
    double? SpeedOverGroundKnots,
    double? CourseOverGroundTrueDegrees,
    double? RateOfTurnDegreesPerMinute = null);

public enum MooringAlertLevel { Normal, Caution, Warning, Critical, Invalid }

public sealed record MooringLimits(
    TimeSpan MaximumFixAge,
    double CautionDistanceMetres,
    double WarningDistanceMetres,
    double CriticalDistanceMetres,
    double MaximumClosingSpeedKnots,
    double MaximumLateralSpeedKnots)
{
    public static MooringLimits Default { get; } = new(
        TimeSpan.FromSeconds(3), 30, 10, 3, 1.0, 0.5);
}

public sealed record MooringSolution(
    GeoPosition AntennaPosition,
    GeoPosition VesselCentrePosition,
    double DistanceToBerthMetres,
    double HullClearanceToBerthMetres,
    double AlongBerthPositionMetres,
    double ClosingSpeedKnots,
    double LateralSpeedKnots,
    double? EstimatedContactSeconds,
    MooringAlertLevel AlertLevel,
    IReadOnlyList<string> Alerts);

/// <summary>
/// Computes local berth-relative geometry and motion. This is advisory only:
/// it does not replace visual lookout, bridge procedures, tug/pilot advice or certified docking sensors.
/// </summary>
public static class MooringCalculator
{
    private const double EarthRadiusMetres = 6371008.8;
    private const double KnotsToMetresPerSecond = 0.5144444444444445;

    public static MooringSolution Calculate(
        MooringObservation observation,
        VesselGeometry vessel,
        BerthFace berth,
        DateTimeOffset now,
        MooringLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(berth);
        limits ??= MooringLimits.Default;
        Validate(observation, vessel, berth, limits);

        var age = now - observation.Timestamp;
        if (age < TimeSpan.FromSeconds(-2) || age > limits.MaximumFixAge)
            throw new InvalidOperationException("GNSS observation is stale or from the future.");

        if (observation.HeadingTrueDegrees is not double heading ||
            observation.SpeedOverGroundKnots is not double sog ||
            observation.CourseOverGroundTrueDegrees is not double cog)
            throw new InvalidOperationException("Heading, SOG and COG are required for berth-relative motion.");

        var originLat = observation.GnssPosition.Latitude;
        var originLon = observation.GnssPosition.Longitude;
        var berthStart = ToLocal(berth.Start, originLat, originLon);
        var berthEnd = ToLocal(berth.End, originLat, originLon);
        var dx = berthEnd.East - berthStart.East;
        var dy = berthEnd.North - berthStart.North;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1) throw new ArgumentException("Berth face must be at least one metre long.", nameof(berth));

        var ux = dx / length;
        var uy = dy / length;
        // Left-hand normal of the directed berth face.
        var nx = -uy;
        var ny = ux;

        var headingRad = DegreesToRadians(NormalizeDegrees(heading));
        var antennaEast = vessel.AntennaForwardOfCentreMetres * Math.Sin(headingRad)
                        + vessel.AntennaStarboardOfCentreMetres * Math.Cos(headingRad);
        var antennaNorth = vessel.AntennaForwardOfCentreMetres * Math.Cos(headingRad)
                         - vessel.AntennaStarboardOfCentreMetres * Math.Sin(headingRad);
        var centre = new LocalPoint(-antennaEast, -antennaNorth);

        var cogRad = DegreesToRadians(NormalizeDegrees(cog));
        var speed = sog * KnotsToMetresPerSecond;
        var velocityEast = speed * Math.Sin(cogRad);
        var velocityNorth = speed * Math.Cos(cogRad);

        var relativeEast = -antennaEast - berthStart.East;
        var relativeNorth = -antennaNorth - berthStart.North;
        var signedDistance = relativeEast * nx + relativeNorth * ny;
        var along = relativeEast * ux + relativeNorth * uy;
        var distance = Math.Abs(signedDistance);
        // Support radius of the rectangular vessel footprint projected onto the berth normal.
        var starboardEast = Math.Cos(headingRad);
        var starboardNorth = -Math.Sin(headingRad);
        var halfFootprint = (vessel.LengthMetres / 2) * Math.Abs(Math.Sin(headingRad) * nx + Math.Cos(headingRad) * ny)
                          + (vessel.BeamMetres / 2) * Math.Abs(starboardEast * nx + starboardNorth * ny);
        var hullClearance = distance - halfFootprint;
        var normalVelocity = velocityEast * nx + velocityNorth * ny;
        // Positive closing speed means motion toward the berth face from the vessel's current side.
        var closing = -Math.Sign(signedDistance) * normalVelocity;
        var lateral = velocityEast * ux + velocityNorth * uy;
        var contact = closing > 0.01 ? Math.Max(0, hullClearance) / closing : (double?)null;

        var centrePosition = FromLocal(centre, originLat, originLon);
        var antennaPosition = observation.GnssPosition;
        var alerts = new List<string>();
        if (hullClearance <= limits.CriticalDistanceMetres) alerts.Add("Critical: vessel hull clearance is at or below the critical limit.");
        else if (hullClearance <= limits.WarningDistanceMetres) alerts.Add("Warning: vessel hull clearance is low.");
        else if (hullClearance <= limits.CautionDistanceMetres) alerts.Add("Caution: vessel hull is approaching the berth face.");

        if (closing > limits.MaximumClosingSpeedKnots * KnotsToMetresPerSecond)
            alerts.Add("Closing speed exceeds the configured limit.");
        if (Math.Abs(lateral) > limits.MaximumLateralSpeedKnots * KnotsToMetresPerSecond)
            alerts.Add("Along-berth speed exceeds the configured limit.");

        var level = alerts.Any(a => a.StartsWith("Critical", StringComparison.Ordinal)) ? MooringAlertLevel.Critical
            : alerts.Any(a => a.StartsWith("Warning", StringComparison.Ordinal)) ? MooringAlertLevel.Warning
            : alerts.Count > 0 ? MooringAlertLevel.Caution : MooringAlertLevel.Normal;

        return new MooringSolution(antennaPosition, centrePosition, distance, hullClearance, along,
            closing / KnotsToMetresPerSecond, lateral / KnotsToMetresPerSecond,
            contact, level, alerts);
    }

    private static void Validate(MooringObservation o, VesselGeometry v, BerthFace b, MooringLimits l)
    {
        ValidatePosition(o.GnssPosition, nameof(o.GnssPosition));
        ValidatePosition(b.Start, nameof(b.Start));
        ValidatePosition(b.End, nameof(b.End));
        if (!double.IsFinite(v.LengthMetres) || v.LengthMetres <= 0 ||
            !double.IsFinite(v.BeamMetres) || v.BeamMetres <= 0 ||
            !double.IsFinite(v.AntennaForwardOfCentreMetres) ||
            !double.IsFinite(v.AntennaStarboardOfCentreMetres))
            throw new ArgumentOutOfRangeException(nameof(v), "Vessel dimensions and antenna offsets must be finite; dimensions must be positive.");
        if (o.HeadingTrueDegrees is double h && !double.IsFinite(h) ||
            o.SpeedOverGroundKnots is double s && (!double.IsFinite(s) || s < 0) ||
            o.CourseOverGroundTrueDegrees is double c && !double.IsFinite(c))
            throw new ArgumentOutOfRangeException(nameof(o), "Navigation values must be finite and SOG cannot be negative.");
        if (l.MaximumFixAge <= TimeSpan.Zero || l.CautionDistanceMetres < l.WarningDistanceMetres ||
            l.WarningDistanceMetres < l.CriticalDistanceMetres || l.CriticalDistanceMetres < 0 ||
            l.MaximumClosingSpeedKnots < 0 || l.MaximumLateralSpeedKnots < 0)
            throw new ArgumentException("Mooring limits are inconsistent.", nameof(l));
    }

    private static void ValidatePosition(GeoPosition p, string name)
    {
        if (!double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude) ||
            p.Latitude is < -90 or > 90 || p.Longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(name, "Position must be valid WGS-84 latitude/longitude.");
    }

    private readonly record struct LocalPoint(double East, double North);

    private static LocalPoint ToLocal(GeoPosition p, double originLat, double originLon)
    {
        var lat0 = DegreesToRadians(originLat);
        var east = DegreesToRadians(p.Longitude - originLon) * EarthRadiusMetres * Math.Cos(lat0);
        var north = DegreesToRadians(p.Latitude - originLat) * EarthRadiusMetres;
        return new LocalPoint(east, north);
    }

    private static GeoPosition FromLocal(LocalPoint p, double originLat, double originLon)
    {
        var lat = originLat + RadiansToDegrees(p.North / EarthRadiusMetres);
        var cos = Math.Cos(DegreesToRadians(originLat));
        if (Math.Abs(cos) < 1e-8) throw new ArgumentOutOfRangeException(nameof(originLat), "Local tangent conversion is unstable near the poles.");
        var lon = originLon + RadiansToDegrees(p.East / (EarthRadiusMetres * cos));
        return new GeoPosition(lat, lon);
    }

    private static double NormalizeDegrees(double value) => (value % 360 + 360) % 360;
    private static double DegreesToRadians(double value) => value * Math.PI / 180;
    private static double RadiansToDegrees(double value) => value * 180 / Math.PI;
}
