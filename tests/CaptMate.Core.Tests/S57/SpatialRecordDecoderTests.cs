using System.Buffers.Binary;
using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class SpatialRecordDecoderTests
{
    [Fact]
    public void DecodeVrid_UsesOnlyTheEightStandardSubfieldBytes()
    {
        byte[] data = new byte[8];
        data[0] = 130;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(1, 4), 77);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(5, 2), 2);
        data[7] = 3;

        var identifier = SpatialRecordDecoder.DecodeVrid(data);

        Assert.Equal((uint)77, identifier.RecordId);
        Assert.Equal((ushort)2, identifier.RecordVersion);
        Assert.Equal((byte)3, identifier.UpdateInstruction);
        Assert.Throws<InvalidDataException>(() => SpatialRecordDecoder.DecodeVrid([.. data, 0]));
    }

    [Fact]
    public void Decode2D_ConvertsBigEndianCoordinates()
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(0, 4), 25000000);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4, 4), 55000000);
        var point = Assert.Single(SpatialCoordinateDecoder.Decode2D(bytes, 1000000));
        Assert.Equal(55, point.Longitude);
        Assert.Equal(25, point.Latitude);
    }

    [Fact]
    public void Decode3D_PreservesDepth()
    {
        byte[] bytes = new byte[12];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(0, 4), 1000000);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4, 4), 2000000);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 125);
        var point = Assert.Single(SpatialCoordinateDecoder.Decode3D(bytes, 1000000, 10));
        Assert.Equal(2, point.Longitude);
        Assert.Equal(1, point.Latitude);
        Assert.Equal(12.5, point.Depth);
    }

    [Fact]
    public void DecodeVrpt_PreservesRecordIdentityAndTopology()
    {
        byte[] data = new byte[9];
        data[0] = 120;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(1, 4), 77);
        data[5] = 1; data[6] = 2; data[7] = 1; data[8] = 0;
        var reference = Assert.Single(SpatialRecordDecoder.DecodeConnectedNodeReferences(data));
        Assert.Equal((byte)120, reference.RecordName);
        Assert.Equal((uint)77, reference.RecordId);
        Assert.Equal((byte)1, reference.Topology);
    }

    [Fact]
    public void CoordinateTransform_RoundTrips()
    {
        var original = new GeoCoordinate(55.27, 25.2);
        var projected = CoordinateTransform.ToWebMercator(original);
        var restored = CoordinateTransform.FromWebMercator(projected.X, projected.Y);
        Assert.Equal(original.Longitude, restored.Longitude, 8);
        Assert.Equal(original.Latitude, restored.Latitude, 8);
    }
}

