using System.Buffers.Binary;
using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class FeatureRecordDecoderTests
{
    [Fact]
    public void DecodeFrid_MapsAllIdentifierFields()
    {
        byte[] data = [100, 0, 0, 0, 42, 1, 2, 0, 3, 0, 1, 1];
        var frid = FeatureRecordDecoder.DecodeFrid(data);
        Assert.Equal((uint)42, frid.RecordId);
        Assert.Equal((ushort)3, frid.ObjectClass);
        Assert.Equal((ushort)1, frid.RecordVersion);
    }

    [Fact]
    public void DecodeFrid_RejectsInvalidRecordIdentityAndUpdateInstruction()
    {
        byte[] data = [100, 0, 0, 0, 42, 1, 2, 0, 3, 0, 1, 4];
        Assert.Throws<InvalidDataException>(() => FeatureRecordDecoder.DecodeFrid(data));
        data[11] = 1;
        data[0] = 101;
        Assert.Throws<InvalidDataException>(() => FeatureRecordDecoder.DecodeFrid(data));
        Assert.Throws<InvalidDataException>(() => FeatureRecordDecoder.DecodeFrid([.. data, 0]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void DecodeFrid_RejectsRecordVersionsOutsideSupportedRange(ushort version)
    {
        byte[] data = [100, 0, 0, 0, 42, 1, 2, 0, 3, 0, 1, 1];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(9, 2), version);

        Assert.Throws<InvalidDataException>(() => FeatureRecordDecoder.DecodeFrid(data));
    }

    [Fact]
    public void DecodeFoid_MapsAgencyFeatureAndSubdivision()
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(0, 2), 540);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(2, 4), 123456);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6, 2), 2);
        var foid = FeatureRecordDecoder.DecodeFoid(data);
        Assert.Equal((ushort)540, foid.Agency);
        Assert.Equal((uint)123456, foid.FeatureId);
        Assert.Equal((ushort)2, foid.Subdivision);
    }

    [Fact]
    public void DecodeDspm_UsesCoordinateMultipliers()
    {
        byte[] data = new byte[24];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16, 4), 10000000);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20, 4), 10);
        var dspm = ChartDisplayParameters.DecodeDspm(data);
        Assert.Equal(10000000, dspm.CoordinateMultiplier);
        Assert.Equal(10, dspm.SoundingMultiplier);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16, 4), -1);
        Assert.Throws<InvalidDataException>(() => ChartDisplayParameters.DecodeDspm(data));
    }
}
