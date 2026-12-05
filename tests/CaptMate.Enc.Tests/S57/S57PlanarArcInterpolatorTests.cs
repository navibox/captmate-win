using CaptMate.Core.Enc;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57PlanarArcInterpolatorTests
{
    [Fact]
    public void Interpolate_CircularArc_PreservesEndpointsAndBoundsSegmentSpacing()
    {
        var definition = new S57ArcCurveDefinition(
            S57ArcCurveType.ArcThreePointCentre,
            S57ConstructionSurface.Planar,
            Order: 0,
            Resolution: 1m,
            FloatingPointMultiplier: 1,
            Arcs:
            [
                new S57Arc(
                    new S57Coordinate2D(0, 10),
                    new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(-10, 0))
            ],
            EllipticalArcs: [],
            ControlPoints: []);

        var paths = S57PlanarArcInterpolator.Interpolate(
            definition, compilationScale: 100, coordinateMultiplier: 1,
            coordinateUnitsPerMeter: 1);

        var path = Assert.Single(paths);
        Assert.True(path.Count > 2);
        Assert.Equal(new S57PlanarCoordinate(0, 10), path[0]);
        Assert.Equal(new S57PlanarCoordinate(-10, 0), path[^1]);
        for (var i = 1; i < path.Count; i++)
        {
            var dy = path[i].Y - path[i - 1].Y;
            var dx = path[i].X - path[i - 1].X;
            Assert.True((double)(dy * dy + dx * dx) <= 1.000001,
                "Interpolated circular arc segments must respect the requested maximum spacing.");
        }
    }

    [Fact]
    public void Interpolate_EllipticalArc_PreservesEndpointsAndUsesBothAxes()
    {
        var definition = new S57ArcCurveDefinition(
            S57ArcCurveType.EllipticalArc,
            S57ConstructionSurface.Planar,
            Order: 0,
            Resolution: 1m,
            FloatingPointMultiplier: 1,
            Arcs: [],
            EllipticalArcs:
            [
                new S57EllipticalArc(
                    new S57Coordinate2D(0, 10),
                    new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(-5, 0),
                    new S57Coordinate2D(0, 10),
                    new S57Coordinate2D(5, 0))
            ],
            ControlPoints: []);

        var paths = S57PlanarArcInterpolator.Interpolate(
            definition, compilationScale: 100, coordinateMultiplier: 1,
            coordinateUnitsPerMeter: 1);

        var path = Assert.Single(paths);
        Assert.True(path.Count > 2);
        Assert.Equal(new S57PlanarCoordinate(0, 10), path[0]);
        Assert.Equal(new S57PlanarCoordinate(-5, 0), path[^1]);
        Assert.Contains(path, point => point.Y < -4.9m);
    }

    [Fact]
    public void Interpolate_RejectsNonPerpendicularEllipseAxes()
    {
        var definition = new S57ArcCurveDefinition(
            S57ArcCurveType.EllipticalArc,
            S57ConstructionSurface.Planar,
            0, 1m, 1, [],
            [
                new S57EllipticalArc(
                    new S57Coordinate2D(0, 10),
                    new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(-5, 0),
                    new S57Coordinate2D(0, 10),
                    new S57Coordinate2D(4, 2))
            ], []);

        Assert.Throws<Iso8211Exception>(() =>
            S57PlanarArcInterpolator.Interpolate(definition, 100, 1, 1));
    }
}
