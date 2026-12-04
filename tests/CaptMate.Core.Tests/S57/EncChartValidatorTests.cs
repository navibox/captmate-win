using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class EncChartValidatorTests
{
    [Fact]
    public void Validate_ReportsMissingFeaturesAndSpatialRecords()
    {
        var report = EncChartValidator.Validate(new ChartDataset());
        Assert.False(report.IsValid);
        Assert.Contains(report.Errors, e => e.Contains("feature", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(report.Errors, e => e.Contains("spatial", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SpatialObjects_UseRecordNameAndRecordIdAsCompositeKey()
    {
        var chart = new ChartDataset();
        chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(110, 7, 1, 1, SpatialRecordType.IsolatedNode, 0), [new GeoCoordinate(1, 1)], []));
        chart.AddSpatialObject(new SpatialObject(new SpatialRecordIdentifier(120, 7, 1, 1, SpatialRecordType.ConnectedNode, 0), [new GeoCoordinate(2, 2)], []));
        Assert.Collection(chart.SpatialObjects.Values, _ => { }, _ => { });
    }

    [Fact]
    public void BuildGeometry_InsertsEdgeEndpointCoordinatesInOrder()
    {
        var chart = new ChartDataset();
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(120, 10, 1, 1, SpatialRecordType.ConnectedNode, 0),
            [new GeoCoordinate(0, 0)], []));
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(120, 11, 1, 1, SpatialRecordType.ConnectedNode, 0),
            [new GeoCoordinate(2, 0)], []));
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(130, 20, 1, 1, SpatialRecordType.Edge, 0),
            [new GeoCoordinate(1, 1)],
            [new SpatialNodeReference(120, 10, 1, 1, 1, 0), new SpatialNodeReference(120, 11, 1, 1, 2, 0)]));
        var feature = new FeatureObject(new FeatureRecordIdentifier(100, 1, 2, 1, 1, 1, 1));
        feature.AddSpatialReferences([new FeatureSpatialReference(130, 20, 1, 1, 0)]);
        var geometry = chart.BuildGeometry(feature);
        Assert.Collection(geometry,
            p => Assert.Equal(0, p.Longitude),
            p => Assert.Equal(1, p.Longitude),
            p => Assert.Equal(2, p.Longitude));
    }

    [Fact]
    public void Validate_ReportsUnresolvedFeatureSpatialReference()
    {
        var chart = new ChartDataset();
        var feature = new FeatureObject(new FeatureRecordIdentifier(100, 1, 1, 1, 1, 1, 1));
        feature.AddSpatialReferences([new FeatureSpatialReference(120, 99, 1, 1, 0)]);
        chart.AddFeature(feature);
        chart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(120, 1, 1, 1, SpatialRecordType.ConnectedNode, 0),
            [new GeoCoordinate(0, 0)], []));
        var report = EncChartValidator.Validate(chart);
        Assert.Contains(report.Warnings, warning => warning.Contains("99"));
    }
}
