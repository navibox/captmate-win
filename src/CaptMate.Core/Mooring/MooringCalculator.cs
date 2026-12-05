namespace CaptMate.Core.Mooring;

/// <summary>Geographic position in WGS-84 decimal degrees.</summary>
public readonly record struct GeoPosition(double Latitude, double Longitude);

/// <summary>Vessel reference-point offsets measured from the GNSS antenna.</summary>
public sealed record VesselGeometry(double LengthMetres, double BeamMetres,
    double AntennaForwardOfCentreMetres, double AntennaStarboardOfCentreMetres);

/// <summary>A finite berth polyline. Start/End remain the compatibility endpoints for legacy callers.</summary>
public sealed record BerthFace(string Name, GeoPosition Start, GeoPosition End)
{
    /// <summary>Ordered WGS-84 vertices; when omitted the legacy Start/End segment is used.</summary>
    public IReadOnlyList<GeoPosition> Points { get; init; } = new[] { Start, End };

    public static BerthFace FromPoints(string name, IReadOnlyList<GeoPosition> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2) throw new ArgumentException("A berth polyline requires at least two points.", nameof(points));
        return new BerthFace(name, points[0], points[^1]) { Points = points.ToArray() };
    }
}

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

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaximumFixAge <= TimeSpan.Zero || MaximumFixAge > TimeSpan.FromMinutes(1))
            errors.Add("Maximum GNSS fix age must be greater than zero and no more than 60 seconds.");
        if (!double.IsFinite(CautionDistanceMetres) || CautionDistanceMetres <= 0 ||
            !double.IsFinite(WarningDistanceMetres) || WarningDistanceMetres < 0 ||
            !double.IsFinite(CriticalDistanceMetres) || CriticalDistanceMetres < 0 ||
            CautionDistanceMetres < WarningDistanceMetres ||
            WarningDistanceMetres < CriticalDistanceMetres)
            errors.Add("Clearance thresholds must be finite and satisfy caution >= warning >= critical >= 0.");
        if (!double.IsFinite(MaximumClosingSpeedKnots) || MaximumClosingSpeedKnots < 0 ||
            !double.IsFinite(MaximumLateralSpeedKnots) || MaximumLateralSpeedKnots < 0)
            errors.Add("Mooring speed thresholds must be finite and non-negative.");
        return errors;
    }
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
        var vertices = berth.Points?.ToArray() ?? new[] { berth.Start, berth.End };
        if (vertices.Length < 2)
            throw new ArgumentException("A berth polyline requires at least two points.", nameof(berth));
        var localBerth = vertices.Select(point => ToLocal(point, originLat, originLon)).ToArray();
        var segmentLengths = new double[localBerth.Length - 1];
        var totalLength = 0d;
        for (var i = 0; i < segmentLengths.Length; i++)
        {
            var dx = localBerth[i + 1].East - localBerth[i].East;
            var dy = localBerth[i + 1].North - localBerth[i].North;
            segmentLengths[i] = Math.Sqrt(dx * dx + dy * dy);
            if (!double.IsFinite(segmentLengths[i]) || segmentLengths[i] < 0.01)
                throw new ArgumentException("Berth polyline contains a zero-length or near-duplicate segment.", nameof(berth));
            totalLength += segmentLengths[i];
        }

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

        // Select the nearest finite segment to the vessel centre. Its local tangent
        // defines along-berth motion; cumulative segment lengths define chainage.
        var bestDistanceSquared = double.PositiveInfinity;
        var along = 0d;
        var ux = 0d;
        var uy = 0d;
        var nearestPoint = default(LocalPoint);
        var nearestSegmentStart = default(LocalPoint);
        for (var i = 0; i < segmentLengths.Length; i++)
        {
            var a = localBerth[i];
            var b = localBerth[i + 1];
            var dx = b.East - a.East;
            var dy = b.North - a.North;
            var length = segmentLengths[i];
            var t = Math.Clamp(((centre.East - a.East) * dx + (centre.North - a.North) * dy) / (length * length), 0, 1);
            var projected = new LocalPoint(a.East + t * dx, a.North + t * dy);
            var ex = centre.East - projected.East;
            var ey = centre.North - projected.North;
            var distanceSquared = ex * ex + ey * ey;
            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                nearestPoint = projected;
                nearestSegmentStart = a;
                ux = dx / length;
                uy = dy / length;
                along = segmentLengths.Take(i).Sum() + t * length;
            }
        }

        // Left-hand normal of the nearest directed segment.
        var nx = -uy;
        var ny = ux;
        var relativeEast = centre.East - nearestPoint.East;
        var relativeNorth = centre.North - nearestPoint.North;
        var signedDistance = relativeEast * nx + relativeNorth * ny;
        var distance = Math.Sqrt(bestDistanceSquared);
        // Hull clearance is the minimum finite-segment distance over every
        // berth segment, including segment endpoints and hull corners.
        var hullClearance = localBerth.Zip(localBerth.Skip(1),
            (start, end) => DistanceBetweenBerthAndHull(
                centre, headingRad, vessel.LengthMetres, vessel.BeamMetres, start, end))
            .Min();
        var normalVelocity = velocityEast * nx + velocityNorth * ny;
        // Positive closing speed means motion toward the nearest local berth face.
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

    
    private static double DistanceBetweenBerthAndHull(
        LocalPoint centre, double headingRadians, double length, double beam,
        LocalPoint berthStart, LocalPoint berthEnd)
    {
        var forward = new LocalPoint(Math.Sin(headingRadians), Math.Cos(headingRadians));
        var starboard = new LocalPoint(Math.Cos(headingRadians), -Math.Sin(headingRadians));
        var halfLength = length / 2;
        var halfBeam = beam / 2;

        LocalPoint Corner(double along, double across) => new(
            centre.East + along * forward.East + across * starboard.East,
            centre.North + along * forward.North + across * starboard.North);

        var hull = new[]
        {
            Corner(-halfLength, -halfBeam),
            Corner( halfLength, -halfBeam),
            Corner( halfLength,  halfBeam),
            Corner(-halfLength,  halfBeam)
        };

        if (PointInConvexRectangle(berthStart, hull) ||
            PointInConvexRectangle(berthEnd, hull))
            return 0;

        var minimum = double.PositiveInfinity;
        for (var i = 0; i < hull.Length; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Length];
            if (SegmentsIntersect(berthStart, berthEnd, a, b))
                return 0;

            minimum = Math.Min(minimum, SegmentDistance(berthStart, berthEnd, a, b));
        }
        return minimum;
    }

    private static bool PointInConvexRectangle(LocalPoint point, IReadOnlyList<LocalPoint> polygon)
    {
        var hasPositive = false;
        var hasNegative = false;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var cross = (b.East - a.East) * (point.North - a.North)
                      - (b.North - a.North) * (point.East - a.East);
            hasPositive |= cross > 1e-8;
            hasNegative |= cross < -1e-8;
            if (hasPositive && hasNegative) return false;
        }
        return true;
    }

    private static double SegmentDistance(LocalPoint a, LocalPoint b, LocalPoint c, LocalPoint d)
    {
        if (SegmentsIntersect(a, b, c, d)) return 0;
        return Math.Min(
            Math.Min(PointSegmentDistance(a, c, d), PointSegmentDistance(b, c, d)),
            Math.Min(PointSegmentDistance(c, a, b), PointSegmentDistance(d, a, b)));
    }

    private static double PointSegmentDistance(LocalPoint p, LocalPoint a, LocalPoint b)
    {
        var dx = b.East - a.East;
        var dy = b.North - a.North;
        var denominator = dx * dx + dy * dy;
        if (denominator <= 1e-12)
            return Math.Sqrt((p.East - a.East) * (p.East - a.East) +
                             (p.North - a.North) * (p.North - a.North));
        var t = Math.Clamp(((p.East - a.East) * dx + (p.North - a.North) * dy) / denominator, 0, 1);
        var ex = p.East - (a.East + t * dx);
        var ey = p.North - (a.North + t * dy);
        return Math.Sqrt(ex * ex + ey * ey);
    }

    private static bool SegmentsIntersect(LocalPoint a, LocalPoint b, LocalPoint c, LocalPoint d)
    {
        static double Cross(LocalPoint p, LocalPoint q, LocalPoint r) =>
            (q.East - p.East) * (r.North - p.North) -
            (q.North - p.North) * (r.East - p.East);

        var abC = Cross(a, b, c);
        var abD = Cross(a, b, d);
        var cdA = Cross(c, d, a);
        var cdB = Cross(c, d, b);
        const double epsilon = 1e-8;

        if (((abC > epsilon && abD < -epsilon) || (abC < -epsilon && abD > epsilon)) &&
            ((cdA > epsilon && cdB < -epsilon) || (cdA < -epsilon && cdB > epsilon)))
            return true;

        return Math.Abs(abC) <= epsilon && PointSegmentDistance(c, a, b) <= epsilon ||
               Math.Abs(abD) <= epsilon && PointSegmentDistance(d, a, b) <= epsilon ||
               Math.Abs(cdA) <= epsilon && PointSegmentDistance(a, c, d) <= epsilon ||
               Math.Abs(cdB) <= epsilon && PointSegmentDistance(b, c, d) <= epsilon;
    }

    private static void Validate(MooringObservation o, VesselGeometry v, BerthFace b, MooringLimits l)
    {
        ValidatePosition(o.GnssPosition, nameof(o.GnssPosition));
        ValidatePosition(b.Start, nameof(b.Start));
        ValidatePosition(b.End, nameof(b.End));
        var points = b.Points?.ToArray() ?? new[] { b.Start, b.End };
        if (points.Length < 2)
            throw new ArgumentException("Berth polyline requires at least two points.", nameof(b));
        foreach (var point in points) ValidatePosition(point, nameof(b.Points));
        if (!double.IsFinite(v.LengthMetres) || v.LengthMetres <= 0 ||
            !double.IsFinite(v.BeamMetres) || v.BeamMetres <= 0 ||
            !double.IsFinite(v.AntennaForwardOfCentreMetres) ||
            !double.IsFinite(v.AntennaStarboardOfCentreMetres))
            throw new ArgumentOutOfRangeException(nameof(v), "Vessel dimensions and antenna offsets must be finite; dimensions must be positive.");
        if (o.HeadingTrueDegrees is double h && !double.IsFinite(h) ||
            o.SpeedOverGroundKnots is double s && (!double.IsFinite(s) || s < 0) ||
            o.CourseOverGroundTrueDegrees is double c && !double.IsFinite(c))
            throw new ArgumentOutOfRangeException(nameof(o), "Navigation values must be finite and SOG cannot be negative.");
        var limitErrors = l.Validate();
        if (limitErrors.Count > 0)
            throw new ArgumentException(string.Join(" ", limitErrors), nameof(l));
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
        // Use the shortest signed longitude delta so a berth crossing the
        // antimeridian remains local instead of appearing almost one Earth
        // circumference away.
        var longitudeDelta = NormalizeLongitudeDelta(p.Longitude - originLon);
        var east = DegreesToRadians(longitudeDelta) * EarthRadiusMetres * Math.Cos(lat0);
        var north = DegreesToRadians(p.Latitude - originLat) * EarthRadiusMetres;
        return new LocalPoint(east, north);
    }

    private static GeoPosition FromLocal(LocalPoint p, double originLat, double originLon)
    {
        var lat = originLat + RadiansToDegrees(p.North / EarthRadiusMetres);
        var cos = Math.Cos(DegreesToRadians(originLat));
        if (Math.Abs(cos) < 1e-8) throw new ArgumentOutOfRangeException(nameof(originLat), "Local tangent conversion is unstable near the poles.");
        var lon = NormalizeLongitude(originLon + RadiansToDegrees(p.East / (EarthRadiusMetres * cos)));
        return new GeoPosition(lat, lon);
    }

    private static double NormalizeDegrees(double value) => (value % 360 + 360) % 360;
    private static double NormalizeLongitudeDelta(double value) => (value + 540) % 360 - 180;
    private static double NormalizeLongitude(double value) => (value + 540) % 360 - 180;
    private static double DegreesToRadians(double value) => value * Math.PI / 180;
    private static double RadiansToDegrees(double value) => value * 180 / Math.PI;
}
