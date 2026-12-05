using CaptMate.Core.Enc;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57VectorUpdateTransactionTests
{
    private static S57VectorRecord Vector(int version = 1) =>
        new(
            new S57VectorRecordIdentifier(120, 42, version, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(),
            Array.Empty<S57Coordinate2D>(),
            Array.Empty<S57Coordinate3D>());

    private static S57VectorUpdate Modify(int version) =>
        new(
            new S57VectorRecordIdentifier(120, 42, version, S57RecordUpdateInstruction.Modify),
            null,
            Array.Empty<S57AttributeUpdate>(),
            null,
            Array.Empty<S57VectorPointer>(),
            null,
            Array.Empty<S57Coordinate2D>(),
            Array.Empty<S57Coordinate3D>(),
            Array.Empty<S57RealCoordinate2D>(),
            Array.Empty<S57RealCoordinate3D>());

    [Fact]
    public void Modify_RequiresExactlyNextRecordVersion()
    {
        var baseRecord = Vector();

        var exception = Assert.Throws<Iso8211Exception>(() =>
            S57VectorUpdateTransaction.Apply([baseRecord], [Modify(version: 3)]));

        Assert.Contains("RVER", exception.Message);
        Assert.Equal(1, baseRecord.Identifier.RecordVersion);
    }

    [Fact]
    public void Modify_AdvancesVersionWithoutMutatingBaseRecord()
    {
        var baseRecord = Vector();

        var result = S57VectorUpdateTransaction.Apply([baseRecord], [Modify(version: 2)]);

        var updated = Assert.Single(result);
        Assert.Equal(2, updated.Identifier.RecordVersion);
        Assert.Equal(S57RecordUpdateInstruction.Insert, updated.Identifier.UpdateInstruction);
        Assert.Equal(1, baseRecord.Identifier.RecordVersion);
    }

    [Fact]
    public void Delete_RequiresExactlyNextRecordVersion()
    {
        var baseRecord = Vector();
        var delete = new S57VectorUpdate(
            new S57VectorRecordIdentifier(120, 42, 3, S57RecordUpdateInstruction.Delete),
            null,
            Array.Empty<S57AttributeUpdate>(),
            null,
            Array.Empty<S57VectorPointer>(),
            null,
            Array.Empty<S57Coordinate2D>(),
            Array.Empty<S57Coordinate3D>(),
            Array.Empty<S57RealCoordinate2D>(),
            Array.Empty<S57RealCoordinate3D>());

        var exception = Assert.Throws<Iso8211Exception>(() =>
            S57VectorUpdateTransaction.Apply([baseRecord], [delete]));

        Assert.Contains("RVER", exception.Message);
        Assert.Single(new[] { baseRecord });
    }
}
