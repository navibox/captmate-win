using CaptMate.Core.Enc;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57FeatureUpdateTransactionTests
{
    private static S57FeatureObject Feature(int version = 1)
    {
        var frid = new S57FeatureRecordIdentifier(
            "FE", 42, S57FeaturePrimitive.NoGeometry, 1, 1,
            version, S57RecordUpdateInstruction.Insert);
        return new S57FeatureObject(
            new S57RecordIdentity("FE", 42),
            frid,
            new S57FeatureObjectIdentifier("00", 100, 1),
            Array.Empty<S57FeatureAttribute>(),
            Array.Empty<S57FeatureAttribute>(),
            Array.Empty<S57FeatureSpatialPointer>());
    }

    private static S57FeatureUpdate Modify(int version) =>
        new(
            new S57RecordIdentity("FE", 42),
            new S57FeatureRecordIdentifier(
                "FE", 42, S57FeaturePrimitive.NoGeometry, 1, 1,
                version, S57RecordUpdateInstruction.Modify),
            null,
            Array.Empty<S57AttributeUpdate>(),
            null,
            Array.Empty<S57FeatureSpatialPointer>());

    [Fact]
    public void Modify_RequiresExactlyNextFeatureRecordVersion()
    {
        var baseFeature = Feature();

        var exception = Assert.Throws<Iso8211Exception>(() =>
            S57FeatureUpdateTransaction.Apply([baseFeature], [Modify(version: 3)]));

        Assert.Contains("RVER", exception.Message);
        Assert.Equal(1, baseFeature.FeatureRecordIdentifier.RecordVersion);
    }

    [Fact]
    public void Modify_AdvancesVersionWithoutMutatingBaseFeature()
    {
        var baseFeature = Feature();

        var result = S57FeatureUpdateTransaction.Apply([baseFeature], [Modify(version: 2)]);

        var updated = Assert.Single(result);
        Assert.Equal(2, updated.FeatureRecordIdentifier.RecordVersion);
        Assert.Equal(S57RecordUpdateInstruction.Insert, updated.FeatureRecordIdentifier.UpdateInstruction);
        Assert.Equal(1, baseFeature.FeatureRecordIdentifier.RecordVersion);
    }

    [Fact]
    public void Delete_RequiresExactlyNextFeatureRecordVersion()
    {
        var baseFeature = Feature();
        var delete = new S57FeatureUpdate(
            new S57RecordIdentity("FE", 42),
            new S57FeatureRecordIdentifier(
                "FE", 42, S57FeaturePrimitive.NoGeometry, 1, 1,
                3, S57RecordUpdateInstruction.Delete),
            null,
            Array.Empty<S57AttributeUpdate>(),
            null,
            Array.Empty<S57FeatureSpatialPointer>());

        var exception = Assert.Throws<Iso8211Exception>(() =>
            S57FeatureUpdateTransaction.Apply([baseFeature], [delete]));

        Assert.Contains("RVER", exception.Message);
        Assert.Equal(1, baseFeature.FeatureRecordIdentifier.RecordVersion);
    }
}
