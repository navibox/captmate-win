using CaptMate.Core.S57;
namespace CaptMate.Enc.Tests.S57;
public sealed class GeometryPartsTests
{
    private static SpatialObject Node(uint id, double x, double y) =>
        new(new SpatialRecordIdentifier(110,id,1,1,SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(x,y)],[]);
    [Fact]
    public void BuildGeometryParts_PreservesIndependentFeatureReferences()
    {
        var chart=new ChartDataset();
        chart.AddSpatialObject(Node(1,1,1)); chart.AddSpatialObject(Node(2,2,2));
        var feature=new FeatureObject(new FeatureRecordIdentifier(1,1,1,3));
        feature.AddSpatialReferences([
            new FeatureSpatialReference(110,1,1,1,0),
            new FeatureSpatialReference(110,2,1,1,0)]);
        var parts=chart.BuildGeometryParts(feature);
        Assert.Equal(2,parts.Count);
        Assert.Single(parts[0]); Assert.Single(parts[1]);
        Assert.Equal(1,parts[0][0].Longitude); Assert.Equal(2,parts[1][0].Longitude);
    }
    [Fact]
    public void SearchAttributes_IsCaseInsensitiveAndIgnoresEmptyQuery()
    {
        var chart=new ChartDataset();
        var feature=new FeatureObject(new FeatureRecordIdentifier(1,1,1,3));
        feature.AddAttributes([new S57Attribute(1,"LIGHTHOUSE")]);
        chart.AddFeature(feature);
        Assert.Single(chart.SearchAttributes("house"));
        Assert.Empty(chart.SearchAttributes(" "));
    }
}