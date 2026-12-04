using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class SpatialGeometryTests
{
    [Fact]
    public void BuildGeometry_RespectsSpatialReferenceOrientation()
    {
        var chart = new ChartDataset();
        var nodeId = new SpatialRecordIdentifier(110, 1, 1, 1, SpatialRecordType.IsolatedNode, 0);
        var edgeId = new SpatialRecordIdentifier(130, 2, 1, 1, SpatialRecordType.Edge, 0);
        chart.AddSpatialObject(new SpatialObject(nodeId, [new GeoCoordinate(10, 20)], []));
        chart.AddSpatialObject(new SpatialObject(edgeId,
            [new GeoCoordinate(11, 21), new GeoCoordinate(12, 22)], [
                new SpatialNodeReference(110, 1, 1, 1, 1, 0),
                new SpatialNodeReference(110, 1, 2, 1, 2, 0)
            ]));
        var feature = new FeatureObjectBuilder()
            .WithFrid(new FeatureRecordIdentifier(100, 7, 1, 1, 1, 1, 1))
            .Build();
        feature.AddSpatialReferences([new FeatureSpatialReference(130, 2, 2, 1, 0)]);

        var geometry = chart.BuildGeometry(feature);

        Assert.Equal(new GeoCoordinate(10, 20), geometry[0]);
        Assert.Equal(new GeoCoordinate(12, 22), geometry[1]);
        Assert.Equal(new GeoCoordinate(11, 21), geometry[2]);
        Assert.Equal(new GeoCoordinate(10, 20), geometry[3]);
    }

    [Fact]
    public void CoordinateDecoder_RejectsPartialTuples()
    {
        Assert.Throws<InvalidDataException>(() => SpatialCoordinateDecoder.Decode2D(new byte[7], 1));
        Assert.Throws<InvalidDataException>(() => SpatialCoordinateDecoder.Decode3D(new byte[11], 1, 1));
    }
}
