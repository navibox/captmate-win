namespace CaptMate.Core.Enc;

public sealed record S57ReferenceEllipsoid
{
    public S57ReferenceEllipsoid(double semiMajorAxisMeters, double inverseFlattening)
    {
        if (!double.IsFinite(semiMajorAxisMeters) || semiMajorAxisMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxisMeters));
        if (!double.IsFinite(inverseFlattening) || inverseFlattening <= 1)
            throw new ArgumentOutOfRangeException(nameof(inverseFlattening));
        SemiMajorAxisMeters = semiMajorAxisMeters;
        InverseFlattening = inverseFlattening;
    }

    public double SemiMajorAxisMeters { get; }
    public double InverseFlattening { get; }
    public static S57ReferenceEllipsoid Wgs84 { get; } =
        new(6_378_137d, 298.257223563d);
}

public sealed record S57GeographicCoordinate(
    double LatitudeDegrees, double LongitudeDegrees);

/// <summary>
/// Reconstructs S-57 ellipsoidal three-point circular arcs on an explicitly
/// supplied reference ellipsoid using Vincenty inverse/direct geodesics.
/// Returned coordinates remain in the source datum; no datum transformation
/// or projection is implied.
/// </summary>
public static class S57EllipsoidalArcInterpolator
{
    private const int MaximumSegmentsPerArc = 1_000_000;
    private const int MaximumIterations = 200;
    private const double ConvergenceTolerance = 1e-12;
    private const double FullCircle = Math.PI * 2;

    public static IReadOnlyList<IReadOnlyList<S57GeographicCoordinate>> Interpolate(
        S57ArcCurveDefinition definition,
        long compilationScale,
        int coordinateMultiplier,
        S57ReferenceEllipsoid ellipsoid)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(ellipsoid);
        if (definition.Type != S57ArcCurveType.ArcThreePointCentre ||
            definition.Surface != S57ConstructionSurface.Ellipsoidal)
            throw new NotSupportedException("Only S-57 ellipsoidal three-point circular arcs are supported.");
        if (definition.Arcs.Count == 0 || definition.EllipticalArcs.Count != 0 ||
            definition.ControlPoints.Count != 0)
            throw new Iso8211Exception("S-57 ellipsoidal circular arc definition has an invalid coordinate payload.");
        if (compilationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(compilationScale));
        if (coordinateMultiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateMultiplier));
        if (definition.Resolution <= 0)
            throw new Iso8211Exception("S-57 ellipsoidal arc resolution must be positive.");

        var spacingMeters = (double)definition.Resolution * compilationScale / 1000d;
        if (!double.IsFinite(spacingMeters) || spacingMeters <= 0)
            throw new Iso8211Exception("S-57 ellipsoidal arc resolution cannot be represented in metres.");

        var result = new List<IReadOnlyList<S57GeographicCoordinate>>(definition.Arcs.Count);
        foreach (var arc in definition.Arcs)
            result.Add(InterpolateOne(arc, spacingMeters, coordinateMultiplier, ellipsoid));
        return result;
    }

    private static IReadOnlyList<S57GeographicCoordinate> InterpolateOne(
        S57Arc arc, double spacingMeters, int coordinateMultiplier,
        S57ReferenceEllipsoid ellipsoid)
    {
        var start = ToGeographic(arc.Start, coordinateMultiplier);
        var centre = ToGeographic(arc.Centre, coordinateMultiplier);
        var end = ToGeographic(arc.End, coordinateMultiplier);
        var startInverse = Inverse(centre, start, ellipsoid);
        var endInverse = Inverse(centre, end, ellipsoid);
        var coordinateQuantizationMeters = Math.PI / 180d *
            ellipsoid.SemiMajorAxisMeters / coordinateMultiplier;
        var radiusTolerance = Math.Max(0.05,
            Math.Max(coordinateQuantizationMeters * 2, startInverse.DistanceMeters * 1e-8));
        if (startInverse.DistanceMeters <= 0 ||
            Math.Abs(startInverse.DistanceMeters - endInverse.DistanceMeters) > radiusTolerance)
            throw new Iso8211Exception("S-57 ellipsoidal circular arc start and end must lie on the same non-zero geodesic circle.");

        // Bearings are clockwise from north, so increasing azimuth follows
        // the S-57 clockwise direction around the centre point.
        var sweep = NormalizePositive(endInverse.InitialBearingRadians -
            startInverse.InitialBearingRadians);
        if (sweep <= 1e-12)
            sweep = FullCircle;

        var approximateLength = startInverse.DistanceMeters * sweep;
        var segmentsValue = Math.Ceiling(approximateLength / spacingMeters);
        if (!double.IsFinite(segmentsValue) || segmentsValue > MaximumSegmentsPerArc)
            throw new Iso8211Exception($"S-57 ellipsoidal arc requires more than {MaximumSegmentsPerArc} interpolation segments.");
        var segments = Math.Max(1, (int)segmentsValue);

        IReadOnlyList<S57GeographicCoordinate>? points = null;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            points = BuildPoints(centre, start, end, startInverse,
                sweep, segments, ellipsoid);
            var maximumDistance = 0d;
            for (var index = 1; index < points.Count; index++)
            {
                var distance = Inverse(points[index - 1], points[index], ellipsoid).DistanceMeters;
                maximumDistance = Math.Max(maximumDistance, distance);
            }
            if (maximumDistance <= spacingMeters * (1 + 1e-8))
                return points;

            var multiplier = Math.Max(2, Math.Ceiling(maximumDistance / spacingMeters));
            if (segments * multiplier > MaximumSegmentsPerArc)
                throw new Iso8211Exception($"S-57 ellipsoidal arc requires more than {MaximumSegmentsPerArc} interpolation segments.");
            segments = checked((int)(segments * multiplier));
        }

        throw new Iso8211Exception("S-57 ellipsoidal arc interpolation did not converge to the requested point spacing.");
    }

    private static IReadOnlyList<S57GeographicCoordinate> BuildPoints(
        S57GeographicCoordinate centre,
        S57GeographicCoordinate start,
        S57GeographicCoordinate end,
        GeodesicInverseResult startInverse,
        double sweep,
        int segments,
        S57ReferenceEllipsoid ellipsoid)
    {
        var points = new List<S57GeographicCoordinate>(segments + 1);
        for (var index = 0; index <= segments; index++)
        {
            if (index == 0)
            {
                points.Add(start);
                continue;
            }
            if (index == segments)
            {
                points.Add(end);
                continue;
            }

            var bearing = startInverse.InitialBearingRadians + sweep * index / segments;
            points.Add(Direct(centre, bearing, startInverse.DistanceMeters, ellipsoid));
        }
        return points;
    }

    private static S57GeographicCoordinate ToGeographic(
        S57Coordinate2D coordinate, int multiplier)
    {
        var latitude = coordinate.Y / (double)multiplier;
        var longitude = coordinate.X / (double)multiplier;
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90 ||
            !double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new Iso8211Exception("S-57 ellipsoidal arc coordinate is outside geographic latitude/longitude ranges.");
        return new S57GeographicCoordinate(latitude, longitude);
    }

    private sealed record GeodesicInverseResult(
        double DistanceMeters, double InitialBearingRadians);

    private static GeodesicInverseResult Inverse(
        S57GeographicCoordinate from,
        S57GeographicCoordinate to,
        S57ReferenceEllipsoid ellipsoid)
    {
        var a = ellipsoid.SemiMajorAxisMeters;
        var f = 1d / ellipsoid.InverseFlattening;
        var b = a * (1 - f);
        var phi1 = DegreesToRadians(from.LatitudeDegrees);
        var phi2 = DegreesToRadians(to.LatitudeDegrees);
        var longitudeDifference = NormalizeRadians(
            DegreesToRadians(to.LongitudeDegrees - from.LongitudeDegrees));
        var u1 = Math.Atan((1 - f) * Math.Tan(phi1));
        var u2 = Math.Atan((1 - f) * Math.Tan(phi2));
        var sinU1 = Math.Sin(u1);
        var cosU1 = Math.Cos(u1);
        var sinU2 = Math.Sin(u2);
        var cosU2 = Math.Cos(u2);
        var lambda = longitudeDifference;
        var sinSigma = 0d;
        var cosSigma = 0d;
        var sigma = 0d;
        var sinAlpha = 0d;
        var cosSquaredAlpha = 0d;
        var cosTwoSigmaM = 0d;
        var converged = false;

        for (var iteration = 0; iteration < MaximumIterations; iteration++)
        {
            var sinLambda = Math.Sin(lambda);
            var cosLambda = Math.Cos(lambda);
            var first = cosU2 * sinLambda;
            var second = cosU1 * sinU2 - sinU1 * cosU2 * cosLambda;
            sinSigma = Math.Sqrt(first * first + second * second);
            if (sinSigma == 0)
                throw new Iso8211Exception("S-57 ellipsoidal arc contains coincident centre and defining point.");
            cosSigma = sinU1 * sinU2 + cosU1 * cosU2 * cosLambda;
            sigma = Math.Atan2(sinSigma, cosSigma);
            sinAlpha = cosU1 * cosU2 * sinLambda / sinSigma;
            cosSquaredAlpha = 1 - sinAlpha * sinAlpha;
            cosTwoSigmaM = cosSquaredAlpha < 1e-15
                ? 0
                : cosSigma - 2 * sinU1 * sinU2 / cosSquaredAlpha;
            var c = f / 16 * cosSquaredAlpha *
                (4 + f * (4 - 3 * cosSquaredAlpha));
            var previous = lambda;
            lambda = longitudeDifference + (1 - c) * f * sinAlpha *
                (sigma + c * sinSigma * (cosTwoSigmaM + c * cosSigma *
                    (-1 + 2 * cosTwoSigmaM * cosTwoSigmaM)));
            if (Math.Abs(lambda - previous) <= ConvergenceTolerance)
            {
                converged = true;
                break;
            }
        }
        if (!converged)
            throw new NotSupportedException("Vincenty inverse geodesic did not converge for this S-57 arc; a robust ellipsoidal geodesic solver is required.");

        var uSquared = cosSquaredAlpha * (a * a - b * b) / (b * b);
        var bigA = 1 + uSquared / 16384 *
            (4096 + uSquared * (-768 + uSquared * (320 - 175 * uSquared)));
        var bigB = uSquared / 1024 *
            (256 + uSquared * (-128 + uSquared * (74 - 47 * uSquared)));
        var deltaSigma = bigB * sinSigma *
            (cosTwoSigmaM + bigB / 4 *
                (cosSigma * (-1 + 2 * cosTwoSigmaM * cosTwoSigmaM) -
                 bigB / 6 * cosTwoSigmaM *
                    (-3 + 4 * sinSigma * sinSigma) *
                    (-3 + 4 * cosTwoSigmaM * cosTwoSigmaM)));
        var distance = b * bigA * (sigma - deltaSigma);
        var initialBearing = Math.Atan2(
            cosU2 * Math.Sin(lambda),
            cosU1 * sinU2 - sinU1 * cosU2 * Math.Cos(lambda));
        return new GeodesicInverseResult(distance, NormalizePositive(initialBearing));
    }

    private static S57GeographicCoordinate Direct(
        S57GeographicCoordinate from,
        double initialBearing,
        double distance,
        S57ReferenceEllipsoid ellipsoid)
    {
        var a = ellipsoid.SemiMajorAxisMeters;
        var f = 1d / ellipsoid.InverseFlattening;
        var b = a * (1 - f);
        var alpha1 = initialBearing;
        var phi1 = DegreesToRadians(from.LatitudeDegrees);
        var lambda1 = DegreesToRadians(from.LongitudeDegrees);
        var tanU1 = (1 - f) * Math.Tan(phi1);
        var cosU1 = 1 / Math.Sqrt(1 + tanU1 * tanU1);
        var sinU1 = tanU1 * cosU1;
        var sinAlpha1 = Math.Sin(alpha1);
        var cosAlpha1 = Math.Cos(alpha1);
        var sigma1 = Math.Atan2(tanU1, cosAlpha1);
        var sinAlpha = cosU1 * sinAlpha1;
        var cosSquaredAlpha = 1 - sinAlpha * sinAlpha;
        var uSquared = cosSquaredAlpha * (a * a - b * b) / (b * b);
        var bigA = 1 + uSquared / 16384 *
            (4096 + uSquared * (-768 + uSquared * (320 - 175 * uSquared)));
        var bigB = uSquared / 1024 *
            (256 + uSquared * (-128 + uSquared * (74 - 47 * uSquared)));
        var sigma = distance / (b * bigA);
        var converged = false;
        for (var iteration = 0; iteration < MaximumIterations; iteration++)
        {
            var twoSigmaM = 2 * sigma1 + sigma;
            var sinSigma = Math.Sin(sigma);
            var cosSigma = Math.Cos(sigma);
            var cosTwoSigmaM = Math.Cos(twoSigmaM);
            var deltaSigma = bigB * sinSigma *
                (cosTwoSigmaM + bigB / 4 *
                    (cosSigma * (-1 + 2 * cosTwoSigmaM * cosTwoSigmaM) -
                     bigB / 6 * cosTwoSigmaM *
                        (-3 + 4 * sinSigma * sinSigma) *
                        (-3 + 4 * cosTwoSigmaM * cosTwoSigmaM)));
            var next = distance / (b * bigA) + deltaSigma;
            if (Math.Abs(next - sigma) <= ConvergenceTolerance)
            {
                sigma = next;
                converged = true;
                break;
            }
            sigma = next;
        }
        if (!converged)
            throw new Iso8211Exception("Vincenty direct geodesic did not converge for an S-57 arc coordinate.");

        var sinFinalSigma = Math.Sin(sigma);
        var cosFinalSigma = Math.Cos(sigma);
        var twoSigmaMFinal = 2 * sigma1 + sigma;
        var cosTwoSigmaMFinal = Math.Cos(twoSigmaMFinal);
        var tmp = sinU1 * sinFinalSigma -
            cosU1 * cosFinalSigma * cosAlpha1;
        var phi2 = Math.Atan2(
            sinU1 * cosFinalSigma + cosU1 * sinFinalSigma * cosAlpha1,
            (1 - f) * Math.Sqrt(sinAlpha * sinAlpha + tmp * tmp));
        var lambda = Math.Atan2(
            sinFinalSigma * sinAlpha1,
            cosU1 * cosFinalSigma - sinU1 * sinFinalSigma * cosAlpha1);
        var c = f / 16 * cosSquaredAlpha *
            (4 + f * (4 - 3 * cosSquaredAlpha));
        var l = lambda - (1 - c) * f * sinAlpha *
            (sigma + c * sinFinalSigma *
                (cosTwoSigmaMFinal + c * cosFinalSigma *
                    (-1 + 2 * cosTwoSigmaMFinal * cosTwoSigmaMFinal)));
        var longitude = NormalizeDegrees(
            from.LongitudeDegrees + RadiansToDegrees(l));
        return new S57GeographicCoordinate(RadiansToDegrees(phi2), longitude);
    }

    private static double NormalizePositive(double angle)
    {
        angle %= FullCircle;
        if (angle < 0)
            angle += FullCircle;
        return angle;
    }

    private static double NormalizeRadians(double angle)
    {
        angle %= FullCircle;
        if (angle > Math.PI)
            angle -= FullCircle;
        if (angle < -Math.PI)
            angle += FullCircle;
        return angle;
    }

    private static double NormalizeDegrees(double angle)
    {
        angle %= 360;
        if (angle > 180)
            angle -= 360;
        if (angle < -180)
            angle += 360;
        return angle;
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
    private static double RadiansToDegrees(double radians) => radians * 180 / Math.PI;
}
