using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class SpatialGeometryTests
{
    [Fact]
    public void BuildGeometry_RespectsSpatialReferenceOrientationAndJoinsEdgeEndpoints()
    {
        var chart = new ChartDataset();
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 1, 1, 1, SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(10, 20)], []));
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 3, 1, 1, SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(13, 23)], []));
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(130, 2, 1, 1, SpatialRecordType.Edge),
            [new GeoCoordinate(10, 20), new GeoCoordinate(11, 21), new GeoCoordinate(12, 22), new GeoCoordinate(13, 23)],
            [
                new SpatialNodeReference(110, 1, 1, 1, 1, 0),
                new SpatialNodeReference(110, 3, 1, 1, 2, 0)
            ]));
        var feature = new FeatureObjectBuilder()
            .WithFrid(new FeatureRecordIdentifier(100, 7, 1, 1, 1, 1, 1))
            .Build();
        feature.AddSpatialReferences([new FeatureSpatialReference(130, 2, 2, 1, 0)]);

        var geometry = chart.BuildGeometry(feature);

        Assert.Equal(
            new[] { new GeoCoordinate(13, 23), new GeoCoordinate(12, 22), new GeoCoordinate(11, 21), new GeoCoordinate(10, 20) },
            geometry);
    }

    [Fact]
    public void BuildGeometryParts_DoesNotJoinDisconnectedFeatureReferences()
    {
        var chart = new ChartDataset();
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 1, 1, 1, SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(1, 1)], []));
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 2, 1, 1, SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(2, 2)], []));
        var feature = new FeatureObject(new FeatureRecordIdentifier(100, 8, 1, 1, 1, 1, 1));
        feature.AddSpatialReferences([
            new FeatureSpatialReference(110, 1, 1, 1, 0),
            new FeatureSpatialReference(110, 2, 1, 1, 0)
        ]);

        var parts = chart.BuildGeometryParts(feature);

        Assert.Equal(2, parts.Count);
        Assert.Equal(new GeoCoordinate(1, 1), Assert.Single(parts[0]));
        Assert.Equal(new GeoCoordinate(2, 2), Assert.Single(parts[1]));
    }

    [Fact]
    public void CoordinateDecoder_RejectsPartialTuples()
    {
        Assert.Throws<InvalidDataException>(() => SpatialCoordinateDecoder.Decode2D(new byte[7], 1));
        Assert.Throws<InvalidDataException>(() => SpatialCoordinateDecoder.Decode3D(new byte[11], 1, 1));
    }
}