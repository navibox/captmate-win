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
