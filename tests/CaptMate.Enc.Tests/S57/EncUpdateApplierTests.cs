using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class EncUpdateApplierTests
{
    private static FeatureObject Feature(uint id, ushort version, byte instruction) =>
        new(new FeatureRecordIdentifier(100, id, 1, 1, 1, version, instruction));

    private static SpatialObject Spatial(uint id, ushort version, byte instruction) =>
        new(new SpatialRecordIdentifier(120, id, version, instruction, SpatialRecordType.ConnectedNode),
            [new GeoCoordinate(id, id)], []);

    [Fact]
    public void Apply_ModifiesFeatureAndSpatialRecordsOnAnIndependentChart()
    {
        var baseChart = new ChartDataset();
        baseChart.AddFeature(Feature(10, 1, 1));
        baseChart.AddSpatialObject(Spatial(20, 1, 1));
        var update = new ChartDataset();
        update.AddFeature(Feature(10, 2, 3));
        update.AddSpatialObject(Spatial(20, 2, 3));

        var result = new EncUpdateApplier().Apply(baseChart, update);

        Assert.Equal((ushort)1, baseChart.Features[10].Frid.RecordVersion);
        Assert.Equal((ushort)1, baseChart.SpatialObjects[new SpatialObjectKey(120, 20)].Identifier.RecordVersion);
        Assert.Equal((ushort)2, result.Features[10].Frid.RecordVersion);
        Assert.Equal((byte)1, result.Features[10].Frid.UpdateInstruction);
        var updatedSpatial = result.SpatialObjects[new SpatialObjectKey(120, 20)];
        Assert.Equal((ushort)2, updatedSpatial.Identifier.RecordVersion);
        Assert.Equal((byte)1, updatedSpatial.Identifier.UpdateInstruction);
    }

    [Fact]
    public void Apply_IsAtomicWhenLaterSpatialVersionIsInvalid()
    {
        var baseChart = new ChartDataset();
        baseChart.AddFeature(Feature(10, 1, 1));
        baseChart.AddSpatialObject(Spatial(20, 1, 1));
        var update = new ChartDataset();
        update.AddFeature(Feature(10, 2, 3));
        update.AddSpatialObject(Spatial(20, 3, 3));

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(baseChart, update));

        Assert.Equal((ushort)1, baseChart.Features[10].Frid.RecordVersion);
        Assert.Equal((ushort)1, baseChart.SpatialObjects[new SpatialObjectKey(120, 20)].Identifier.RecordVersion);
    }

    [Fact]
    public void Apply_RejectsModifyWhenTargetDoesNotExist()
    {
        var update = new ChartDataset();
        update.AddFeature(Feature(10, 2, 3));

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(new ChartDataset(), update));
    }

    [Fact]
    public void Apply_RejectsInsertWhenTargetAlreadyExists()
    {
        var baseChart = new ChartDataset();
        baseChart.AddFeature(Feature(10, 1, 1));
        var update = new ChartDataset();
        update.AddFeature(Feature(10, 1, 1));

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(baseChart, update));
    }

    [Fact]
    public void Apply_RejectsFeatureInsertWithDanglingSpatialReference()
    {
        var update = new ChartDataset();
        var feature = Feature(10, 1, 1);
        feature.AddSpatialReferences([new FeatureSpatialReference(110, 99, 1, 1, 0)]);
        update.AddFeature(feature);

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(new ChartDataset(), update));
    }

    [Fact]
    public void Apply_RejectsSpatialInsertWithDanglingConnectedNodeReference()
    {
        var update = new ChartDataset();
        update.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(130, 20, 1, 1, SpatialRecordType.Edge),
            [new GeoCoordinate(1, 1)],
            [new SpatialNodeReference(110, 99, 1, 1, 1, 0)]));

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(new ChartDataset(), update));
    }

    [Fact]
    public void Apply_RejectsDeletingSpatialRecordStillReferencedByAnEdge()
    {
        var baseChart = new ChartDataset();
        baseChart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 10, 1, 1, SpatialRecordType.IsolatedNode),
            [new GeoCoordinate(1, 1)], []));
        baseChart.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(130, 20, 1, 1, SpatialRecordType.Edge),
            [new GeoCoordinate(1, 1)],
            [new SpatialNodeReference(110, 10, 1, 1, 1, 0)]));
        var update = new ChartDataset();
        update.AddSpatialObject(new SpatialObject(
            new SpatialRecordIdentifier(110, 10, 2, 2, SpatialRecordType.IsolatedNode),
            [], []));

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(baseChart, update));

        Assert.Contains(new SpatialObjectKey(110, 10), baseChart.SpatialObjects.Keys);
    }

    [Fact]
    public void Apply_RejectsNonSequentialUpdateNumber()
    {
        var baseChart = new ChartDataset { Edition = 1, UpdateNumber = 3 };
        var update = new ChartDataset { Edition = 1, UpdateNumber = 5 };

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(baseChart, update));
        Assert.Equal((ushort)3, baseChart.UpdateNumber);
    }

    [Fact]
    public void Apply_RejectsUpdateFromDifferentCellEdition()
    {
        var baseChart = new ChartDataset { Edition = 2, UpdateNumber = 3 };
        var update = new ChartDataset { Edition = 3, UpdateNumber = 4 };

        Assert.Throws<InvalidDataException>(() => new EncUpdateApplier().Apply(baseChart, update));
        Assert.Equal((ushort)2, baseChart.Edition);
    }

    [Fact]
    public void Apply_AcceptsNextSequentialUpdateNumber()
    {
        var baseChart = new ChartDataset { Edition = 2, UpdateNumber = 3 };
        var update = new ChartDataset { Edition = 2, UpdateNumber = 4 };

        var result = new EncUpdateApplier().Apply(baseChart, update);

        Assert.Equal((ushort)4, result.UpdateNumber);
        Assert.Equal((ushort)3, baseChart.UpdateNumber);
    }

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
            new SpatialRecordIdentifier(120, 10, 1, 1, SpatialRecordType.ConnectedNode),
            [new GeoCoordinate(1, 1)], []);
        chart.AddSpatialObject(spatial);
        chart.ApplySpatialUpdate(spatial with
        {
            Identifier = spatial.Identifier with { UpdateInstruction = 2 }
        });
        Assert.Empty(chart.SpatialObjects);
    }
}
