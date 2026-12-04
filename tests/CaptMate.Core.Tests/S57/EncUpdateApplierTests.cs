using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class EncUpdateApplierTests
{
    [Fact]
    public void ApplyFeatureUpdate_DeletesExistingFeature()
    {
        var chart = new ChartDataset();
        chart.AddFeature(new FeatureObject(new FeatureRecordIdentifier(100, 10, 1, 1, 1, 1, 1)));
        chart.ApplyFeatureUpdate(new FeatureObject(new FeatureRecordIdentifier(100, 10, 1, 1, 1, 2, 2)));
        Assert.Empty(chart.Features);
    }

    [Fact]
    public void ApplySpatialUpdate_DeletesByCompositeRecordIdentity()
    {
        var chart = new ChartDataset();
        var spatial = new SpatialObject(
            new SpatialRecordIdentifier(120, 10, 1, 1, SpatialRecordType.ConnectedNode, 0),
            [new GeoCoordinate(1, 1)], []);
        chart.AddSpatialObject(spatial);
        chart.ApplySpatialUpdate(spatial with
        {
            Identifier = spatial.Identifier with { UpdateInstruction = 2 }
        });
        Assert.Empty(chart.SpatialObjects);
    }
}
