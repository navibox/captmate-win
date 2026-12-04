namespace CaptMate.Core.Enc;

/// <summary>
/// A point in the caller's projected coordinate system. Values are not
/// latitude/longitude and must not be passed to geographic rendering directly.
/// </summary>
public sealed record S57PlanarCoordinate(decimal Y, decimal X);

/// <summary>
/// Densifies S-57 planar, three-point circular arcs. The caller supplies the
/// projected-coordinate conversion and compilation scale; this class never
/// assumes that raw S-57 coordinates are metres or geographic degrees.
/// Ellipsoidal arcs and ellipse/spline interpolation remain separate stages.
/// </summary>
public static class S57PlanarArcInterpolator
{
    private const int MaximumSegmentsPerArc = 1_000_000;
    private const double FullCircle = Math.PI * 2;

    public static IReadOnlyList<IReadOnlyList<S57PlanarCoordinate>> Interpolate(
        S57ArcCurveDefinition definition,
        int compilationScale,
        int coordinateMultiplier,
        double coordinateUnitsPerMeter)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Type != S57ArcCurveType.ArcThreePointCentre)
            throw new NotSupportedException("Only S-57 three-point circular arcs can currently be interpolated.");
        if (definition.Surface != S57ConstructionSurface.Planar)
            throw new NotSupportedException("Ellipsoidal S-57 arcs must be reconstructed before map projection.");
        if (compilationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(compilationScale));
        if (coordinateMultiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateMultiplier));
        if (!double.IsFinite(coordinateUnitsPerMeter) || coordinateUnitsPerMeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateUnitsPerMeter));
        if (definition.Resolution <= 0)
            throw new Iso8211Exception("S-57 arc resolution must be positive.");

        // RESO is expressed in chart/map millimetres. Convert it to the
        // caller's projected coordinate units using the compilation scale.
        var spacing = (double)definition.Resolution * compilationScale /
            1000d * coordinateUnitsPerMeter;
        if (!double.IsFinite(spacing) || spacing <= 0)
            throw new Iso8211Exception("S-57 arc resolution cannot be represented in projected coordinate units.");

        var result = new List<IReadOnlyList<S57PlanarCoordinate>>(definition.Arcs.Count);
        foreach (var arc in definition.Arcs)
            result.Add(InterpolateOne(arc, spacing, coordinateMultiplier));
        return result;
    }

    private static double Distance(double x, double y)
    {
        var scale = Math.Max(Math.Abs(x), Math.Abs(y));
        if (scale == 0)
            return 0;
        x /= scale;
        y /= scale;
        return scale * Math.Sqrt(x * x + y * y);
    }

    private static IReadOnlyList<S57PlanarCoordinate> InterpolateOne(
        S57Arc arc, double spacing, int coordinateMultiplier)
    {
        var startX = arc.Start.X / (double)coordinateMultiplier;
        var startY = arc.Start.Y / (double)coordinateMultiplier;
        var centreX = arc.Centre.X / (double)coordinateMultiplier;
        var centreY = arc.Centre.Y / (double)coordinateMultiplier;
        var endX = arc.End.X / (double)coordinateMultiplier;
        var endY = arc.End.Y / (double)coordinateMultiplier;

        var startRadius = Distance(startX - centreX, startY - centreY);
        var endRadius = Distance(endX - centreX, endY - centreY);
        if (!double.IsFinite(startRadius) || startRadius <= 0 ||
            !double.IsFinite(endRadius) ||
            Math.Abs(startRadius - endRadius) > Math.Max(1e-9, startRadius * 1e-8))
            throw new Iso8211Exception("S-57 circular arc start and end points must lie on the same non-zero circle.");

        var startAngle = Math.Atan2(startY - centreY, startX - centreX);
        var endAngle = Math.Atan2(endY - centreY, endX - centreX);
        var clockwiseSweep = endAngle - startAngle;
        while (clockwiseSweep >= 0)
            clockwiseSweep -= FullCircle;
        if (Math.Abs(clockwiseSweep) < 1e-12)
            throw new Iso8211Exception("S-57 circular arc has an indeterminate sweep.");

        var arcLength = startRadius * Math.Abs(clockwiseSweep);
        var segmentsValue = Math.Ceiling(arcLength / spacing);
        if (!double.IsFinite(segmentsValue) || segmentsValue > MaximumSegmentsPerArc)
            throw new Iso8211Exception($"S-57 arc requires more than {MaximumSegmentsPerArc} interpolation segments.");
        var segments = Math.Max(1, (int)segmentsValue);
        var points = new List<S57PlanarCoordinate>(segments + 1);
        for (var index = 0; index <= segments; index++)
        {
            if (index == 0)
            {
                points.Add(new S57PlanarCoordinate((decimal)startY, (decimal)startX));
                continue;
            }
            if (index == segments)
            {
                points.Add(new S57PlanarCoordinate((decimal)endY, (decimal)endX));
                continue;
            }

            var angle = startAngle + clockwiseSweep * index / segments;
            var x = centreX + startRadius * Math.Cos(angle);
            var y = centreY + startRadius * Math.Sin(angle);
            if (!double.IsFinite(x) || !double.IsFinite(y))
                throw new Iso8211Exception("S-57 circular arc interpolation produced a non-finite coordinate.");
            points.Add(new S57PlanarCoordinate((decimal)y, (decimal)x));
        }
        return points;
    }
}
