using CaptMate.Core.Enc;
using CaptMate.Core.Geo;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57ProjectedGeometryConversionTests
{
    private static S57TransverseMercatorProjection CreateProjection() =>
        new(S57ReferenceEllipsoid.Wgs84, 3, 0, 0.9996, 500_000, 0);

    [Fact]
    public void ToGeographic_ConvertsBinaryProjectedNodeCoordinates()
    {
        var projection = CreateProjection();
        var expected = new GeoPosition(0, 3);
        var projected = projection.Project(expected);
        var record = new S57VectorRecord(
            new S57VectorRecordIdentifier(110, 1, 1, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(),
            [new S57Coordinate2D(
                checked((int)Math.Round(projected.Northing * 1000)),
                checked((int)Math.Round(projected.Easting * 1000)))],
            Array.Empty<S57Coordinate3D>());
        var store = new S57VectorRecordStore([record]);

        var geographic = store.ToGeographic(
            new S57CoordinateMultipliers(1000, 1000, S57CoordinateUnits.Projected),
            50_000, projection);
        var converted = geographic.Get(new S57SpatialRecordReference(110, 1));
        var coordinate = Assert.Single(converted.RealCoordinates2D);

        Assert.Equal(expected.LatitudeDegrees, (double)coordinate.Y, 7);
        Assert.Equal(expected.LongitudeDegrees, (double)coordinate.X, 7);
        Assert.Empty(converted.Coordinates2D);
    }

    [Fact]
    public void ToGeographic_ConvertsProjectedSoundingsAndPreservesScaledThirdCoordinate()
    {
        var projection = CreateProjection();
        var expected = new GeoPosition(1, 4);
        var projected = projection.Project(expected);
        var record = new S57VectorRecord(
            new S57VectorRecordIdentifier(110, 2, 1, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(),
            Array.Empty<S57Coordinate2D>(),
            [new S57Coordinate3D(
                checked((int)Math.Round(projected.Northing * 1000)),
                checked((int)Math.Round(projected.Easting * 1000)),
                -1234)]);
        var store = new S57VectorRecordStore([record]);

        var geographic = store.ToGeographic(
            new S57CoordinateMultipliers(1000, 100, S57CoordinateUnits.Projected),
            50_000, projection);
        var converted = geographic.Get(new S57SpatialRecordReference(110, 2));
        var coordinate = Assert.Single(converted.RealCoordinates3D);

        Assert.Equal(expected.LatitudeDegrees, (double)coordinate.Y, 6);
        Assert.Equal(expected.LongitudeDegrees, (double)coordinate.X, 6);
        Assert.Equal(-12.34m, coordinate.ThirdCoordinate);
    }

    [Fact]
    public void ToGeographic_PreservesCurveEndpointsWhenEdgeHasConnectedNodes()
    {
        var projection = CreateProjection();
        var start = new S57Coordinate2D(0, 501_000);
        var end = new S57Coordinate2D(-1_000, 500_000);
        var beginningNode = new S57VectorRecord(
            new S57VectorRecordIdentifier(120, 10, 1, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(), [new S57Coordinate2D(0, 500_900)],
            Array.Empty<S57Coordinate3D>());
        var endingNode = new S57VectorRecord(
            new S57VectorRecordIdentifier(120, 11, 1, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(), [new S57Coordinate2D(-900, 500_000)],
            Array.Empty<S57Coordinate3D>());
        var edge = new S57VectorRecord(
            new S57VectorRecordIdentifier(130, 12, 1, S57RecordUpdateInstruction.Insert),
            [
                new S57VectorPointer(new S57SpatialRecordReference(120, 10),
                    S57PointerOrientation.Forward, S57PointerUsage.Null,
                    S57TopologyIndicator.BeginningNode, S57PointerMasking.Null),
                new S57VectorPointer(new S57SpatialRecordReference(120, 11),
                    S57PointerOrientation.Forward, S57PointerUsage.Null,
                    S57TopologyIndicator.EndNode, S57PointerMasking.Null)
            ],
            Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>())
        {
            ArcCurves =
            [
                new S57ArcCurveDefinition(
                    S57ArcCurveType.ArcThreePointCentre, S57ConstructionSurface.Planar,
                    0, 1_000m, 1,
                    [new S57Arc(start, new S57Coordinate2D(0, 500_000), end)],
                    [], [])
            ]
        };
        var store = new S57VectorRecordStore([beginningNode, endingNode, edge]);

        var geographic = store.ToGeographic(
            new S57CoordinateMultipliers(1, 1, S57CoordinateUnits.Projected),
            100, projection);
        var convertedEdge = geographic.Get(new S57SpatialRecordReference(130, 12));

        Assert.True(convertedEdge.RealCoordinates2D.Count > 2);
        var expectedStart = projection.Unproject(new S57ProjectedCoordinate(501_000, 0));
        var expectedEnd = projection.Unproject(new S57ProjectedCoordinate(500_000, -1_000));
        Assert.Equal(expectedStart.LatitudeDegrees,
            (double)convertedEdge.RealCoordinates2D[0].Y, 7);
        Assert.Equal(expectedStart.LongitudeDegrees,
            (double)convertedEdge.RealCoordinates2D[0].X, 7);
        Assert.Equal(expectedEnd.LatitudeDegrees,
            (double)convertedEdge.RealCoordinates2D[^1].Y, 7);
        Assert.Equal(expectedEnd.LongitudeDegrees,
            (double)convertedEdge.RealCoordinates2D[^1].X, 7);
    }

    [Fact]
    public void ToGeographic_RequiresProjectedCoordinateUnits()
    {
        var store = new S57VectorRecordStore(Array.Empty<S57VectorRecord>());

        Assert.Throws<ArgumentException>(() => store.ToGeographic(
            new S57CoordinateMultipliers(1, 1, S57CoordinateUnits.Geographic),
            50_000, CreateProjection()));
    }
}
