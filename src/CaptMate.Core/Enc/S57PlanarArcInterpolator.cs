namespace CaptMate.Core.Enc;

/// <summary>
/// A point in the caller's projected coordinate system. Values are not
/// latitude/longitude and must not be passed to geographic rendering directly.
/// </summary>
public sealed record S57PlanarCoordinate(decimal Y, decimal X);

/// <summary>
/// Densifies S-57 planar three-point circular and elliptical arcs. The caller
/// supplies the projected-coordinate conversion and compilation scale; this class never
/// assumes that raw S-57 coordinates are metres or geographic degrees.
/// Ellipsoidal arcs and polynomial spline interpolation remain separate stages.
/// </summary>
public static class S57PlanarArcInterpolator
{
    private const int MaximumSegmentsPerArc = 1_000_000;
    private const double FullCircle = Math.PI * 2;

    public static IReadOnlyList<IReadOnlyList<S57PlanarCoordinate>> Interpolate(
        S57ArcCurveDefinition definition,
        long compilationScale,
        int coordinateMultiplier,
        double coordinateUnitsPerMeter)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Type is not (S57ArcCurveType.ArcThreePointCentre or S57ArcCurveType.EllipticalArc))
            throw new NotSupportedException("Only S-57 planar circular and elliptical arcs can currently be interpolated.");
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
        if (definition.Type == S57ArcCurveType.ArcThreePointCentre &&
            (definition.Arcs.Count == 0 || definition.EllipticalArcs.Count != 0 ||
             definition.ControlPoints.Count != 0))
            throw new Iso8211Exception("S-57 circular arc definitions must contain circular arcs only.");
        if (definition.Type == S57ArcCurveType.EllipticalArc &&
            (definition.EllipticalArcs.Count == 0 || definition.Arcs.Count != 0 ||
             definition.ControlPoints.Count != 0))
            throw new Iso8211Exception("S-57 elliptical arc definitions must contain elliptical arcs only.");

        // RESO is expressed in chart/map millimetres. Convert it to the
        // caller's projected coordinate units using the compilation scale.
        var spacing = (double)definition.Resolution * compilationScale /
            1000d * coordinateUnitsPerMeter;
        if (!double.IsFinite(spacing) || spacing <= 0)
            throw new Iso8211Exception("S-57 arc resolution cannot be represented in projected coordinate units.");

        if (definition.Type == S57ArcCurveType.ArcThreePointCentre)
        {
            var arcs = new List<IReadOnlyList<S57PlanarCoordinate>>(definition.Arcs.Count);
            foreach (var arc in definition.Arcs)
                arcs.Add(InterpolateOne(arc, spacing, coordinateMultiplier));
            return arcs;
        }

        var ellipses = new List<IReadOnlyList<S57PlanarCoordinate>>(definition.EllipticalArcs.Count);
        foreach (var ellipse in definition.EllipticalArcs)
            ellipses.Add(InterpolateEllipse(ellipse, spacing, coordinateMultiplier));
        return ellipses;
    }

    private static IReadOnlyList<S57PlanarCoordinate> InterpolateEllipse(
        S57EllipticalArc ellipse, double spacing, int coordinateMultiplier)
    {
        var centreX = ellipse.Centre.X / (double)coordinateMultiplier;
        var centreY = ellipse.Centre.Y / (double)coordinateMultiplier;
        var majorX = ellipse.MajorAxisPoint.X / (double)coordinateMultiplier - centreX;
        var majorY = ellipse.MajorAxisPoint.Y / (double)coordinateMultiplier - centreY;
        var minorX = ellipse.MinorAxisPoint.X / (double)coordinateMultiplier - centreX;
        var minorY = ellipse.MinorAxisPoint.Y / (double)coordinateMultiplier - centreY;
        var majorRadius = Distance(majorX, majorY);
        var minorRadius = Distance(minorX, minorY);
        if (majorRadius <= 0 || minorRadius <= 0 ||
            !double.IsFinite(majorRadius) || !double.IsFinite(minorRadius))
            throw new Iso8211Exception("S-57 ellipse conjugate diameter points must define non-zero finite axes.");

        var normalizedDot = (majorX * minorX + majorY * minorY) /
            (majorRadius * minorRadius);
        if (Math.Abs(normalizedDot) > 1e-6)
            throw new Iso8211Exception("S-57 ellipse major and minor axes must be perpendicular.");

        var determinant = majorX * minorY - majorY * minorX;
        if (Math.Abs(determinant) <= majorRadius * minorRadius * 1e-9)
            throw new Iso8211Exception("S-57 ellipse axes do not define a stable orientation.");

        var startX = ellipse.Start.X / (double)coordinateMultiplier - centreX;
        var startY = ellipse.Start.Y / (double)coordinateMultiplier - centreY;
        var endX = ellipse.End.X / (double)coordinateMultiplier - centreX;
        var endY = ellipse.End.Y / (double)coordinateMultiplier - centreY;
        var startU = (startX * majorX + startY * majorY) / (majorRadius * majorRadius);
        var startV = (startX * minorX + startY * minorY) / (minorRadius * minorRadius);
        var endU = (endX * majorX + endY * majorY) / (majorRadius * majorRadius);
        var endV = (endX * minorX + endY * minorY) / (minorRadius * minorRadius);
        if (Math.Abs(startU * startU + startV * startV - 1) > 1e-6 ||
            Math.Abs(endU * endU + endV * endV - 1) > 1e-6)
            throw new Iso8211Exception("S-57 ellipse start and end points must lie on the defined ellipse.");

        var startAngle = Math.Atan2(startV, startU);
        var endAngle = Math.Atan2(endV, endU);
        var clockwiseSweep = endAngle - startAngle;
        if (determinant > 0)
        {
            while (clockwiseSweep >= 0)
                clockwiseSweep -= FullCircle;
        }
        else
        {
            while (clockwiseSweep <= 0)
                clockwiseSweep += FullCircle;
        }
        if (Math.Abs(clockwiseSweep) < 1e-12)
            throw new Iso8211Exception("S-57 elliptical arc has an indeterminate sweep.");

        var maximumAxis = Math.Max(majorRadius, minorRadius);
        var segmentsValue = Math.Ceiling(maximumAxis * Math.Abs(clockwiseSweep) / spacing);
        if (!double.IsFinite(segmentsValue) || segmentsValue > MaximumSegmentsPerArc)
            throw new Iso8211Exception($"S-57 elliptical arc requires more than {MaximumSegmentsPerArc} interpolation segments.");
        var segments = Math.Max(1, (int)segmentsValue);
        var majorUnitX = majorX / majorRadius;
        var majorUnitY = majorY / majorRadius;
        var minorUnitX = minorX / minorRadius;
        var minorUnitY = minorY / minorRadius;
        var points = new List<S57PlanarCoordinate>(segments + 1);
        for (var index = 0; index <= segments; index++)
        {
            if (index == 0)
            {
                points.Add(new S57PlanarCoordinate(
                    (decimal)(centreY + startY), (decimal)(centreX + startX)));
                continue;
            }
            if (index == segments)
            {
                points.Add(new S57PlanarCoordinate(
                    (decimal)(centreY + endY), (decimal)(centreX + endX)));
                continue;
            }

            var angle = startAngle + clockwiseSweep * index / segments;
            var x = centreX + majorRadius * Math.Cos(angle) * majorUnitX +
                minorRadius * Math.Sin(angle) * minorUnitX;
            var y = centreY + majorRadius * Math.Cos(angle) * majorUnitY +
                minorRadius * Math.Sin(angle) * minorUnitY;
            if (!double.IsFinite(x) || !double.IsFinite(y))
                throw new Iso8211Exception("S-57 elliptical arc interpolation produced a non-finite coordinate.");
            points.Add(new S57PlanarCoordinate((decimal)y, (decimal)x));
        }
        return points;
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
