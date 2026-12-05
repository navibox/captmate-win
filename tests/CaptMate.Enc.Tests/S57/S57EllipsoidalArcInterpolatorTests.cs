using CaptMate.Core.Enc;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57EllipsoidalArcInterpolatorTests
{
    private const int CoordinateMultiplier = 1_000_000;

    [Fact]
    public void Interpolate_Wgs84QuarterArc_PreservesEndpointsAndChartScaleSpacing()
    {
        var definition = new S57ArcCurveDefinition(
            S57ArcCurveType.ArcThreePointCentre,
            S57ConstructionSurface.Ellipsoidal,
            Order: 0,
            Resolution: 100_000m,
            FloatingPointMultiplier: 1,
            Arcs:
            [
                new S57Arc(
                    new S57Coordinate2D(0, -10_000),
                    new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(0, 10_000))
            ],
            EllipticalArcs: [],
            ControlPoints: []);

        var paths = S57EllipsoidalArcInterpolator.Interpolate(
            definition, compilationScale: 1, CoordinateMultiplier,
            S57ReferenceEllipsoid.Wgs84);

        var path = Assert.Single(paths);
        Assert.True(path.Count > 2);
        Assert.Equal(new S57GeographicCoordinate(0, -0.01), path[0]);
        Assert.Equal(new S57GeographicCoordinate(0, 0.01), path[^1]);
        Assert.All(path, point =>
        {
            Assert.InRange(point.LatitudeDegrees, -0.000001, 0.011);
            Assert.InRange(point.LongitudeDegrees, -0.010001, 0.010001);
        });

        var maximumSegmentMeters = 0d;
        for (var index = 1; index < path.Count; index++)
        {
            var latitudeDelta = (path[index].LatitudeDegrees - path[index - 1].LatitudeDegrees) *
                Math.PI / 180 * S57ReferenceEllipsoid.Wgs84.SemiMajorAxisMeters;
            var longitudeDelta = (path[index].LongitudeDegrees - path[index - 1].LongitudeDegrees) *
                Math.PI / 180 * S57ReferenceEllipsoid.Wgs84.SemiMajorAxisMeters;
            maximumSegmentMeters = Math.Max(maximumSegmentMeters,
                Math.Sqrt(latitudeDelta * latitudeDelta + longitudeDelta * longitudeDelta));
        }
        Assert.True(maximumSegmentMeters <= 100.01,
            $"Maximum segment length was {maximumSegmentMeters:F3} m.");
    }

    [Fact]
    public void Interpolate_RejectsPlanarAndUnsupportedCurveDefinitions()
    {
        var planar = new S57ArcCurveDefinition(
            S57ArcCurveType.ArcThreePointCentre, S57ConstructionSurface.Planar,
            0, 100_000m, 1, [], [], []);

        Assert.Throws<NotSupportedException>(() =>
            S57EllipsoidalArcInterpolator.Interpolate(
                planar, 1, CoordinateMultiplier, S57ReferenceEllipsoid.Wgs84));

        var ellipse = planar with
        {
            Surface = S57ConstructionSurface.Ellipsoidal,
            Type = S57ArcCurveType.EllipticalArc
        };
        Assert.Throws<NotSupportedException>(() =>
            S57EllipsoidalArcInterpolator.Interpolate(
                ellipse, 1, CoordinateMultiplier, S57ReferenceEllipsoid.Wgs84));
    }

    [Fact]
    public void Interpolate_RejectsInvalidGeographicCoordinates()
    {
        var definition = new S57ArcCurveDefinition(
            S57ArcCurveType.ArcThreePointCentre,
            S57ConstructionSurface.Ellipsoidal,
            0, 100_000m, 1,
            [new S57Arc(
                new S57Coordinate2D(0, 91_000_000),
                new S57Coordinate2D(0, 0),
                new S57Coordinate2D(10_000, 0))],
            [], []);

        Assert.Throws<Iso8211Exception>(() =>
            S57EllipsoidalArcInterpolator.Interpolate(
                definition, 1, CoordinateMultiplier, S57ReferenceEllipsoid.Wgs84));
    }
}
