namespace CaptMate.Core.S57;

public enum SpatialRecordType : byte
{
    IsolatedNode = 110,
    ConnectedNode = 120,
    Edge = 130,
    Face = 140
}

public sealed record SpatialRecordIdentifier(
    byte RecordName,
    uint RecordId,
    ushort RecordVersion,
    byte UpdateInstruction,
    SpatialRecordType Primitive,
    byte RecordUse);

public readonly record struct GeoCoordinate(double Longitude, double Latitude, double? Depth = null);

public sealed record FeatureSpatialReference(byte RecordName, uint RecordId, byte Orientation, byte Usage, byte Mask);

public readonly record struct SpatialObjectKey(byte RecordName, uint RecordId);

public sealed record SpatialNodeReference(byte RecordName, uint RecordId, byte Orientation, byte Usage, byte Topology, byte Mask);

public sealed record SpatialObject(
    SpatialRecordIdentifier Identifier,
    IReadOnlyList<GeoCoordinate> Coordinates,
    IReadOnlyList<SpatialNodeReference> ConnectedReferences);

public static class SpatialCoordinateDecoder
{
    public static IReadOnlyList<GeoCoordinate> Decode2D(
        ReadOnlySpan<byte> data, int coordinateMultiplier)
    {
        if (coordinateMultiplier == 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateMultiplier));
        if (data.Length % 8 != 0)
            throw new InvalidDataException("SG2D data length must be a multiple of eight bytes.");

        var result = new GeoCoordinate[data.Length / 8];
        for (var i = 0; i < result.Length; i++)
        {
            var y = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.Slice(i * 8, 4));
            var x = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.Slice(i * 8 + 4, 4));
            result[i] = new GeoCoordinate(x / (double)coordinateMultiplier, y / (double)coordinateMultiplier);
        }
        return result;
    }

    public static IReadOnlyList<GeoCoordinate> Decode3D(
        ReadOnlySpan<byte> data, int coordinateMultiplier, int soundingMultiplier)
    {
        if (coordinateMultiplier == 0 || soundingMultiplier == 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateMultiplier));
        if (data.Length % 12 != 0)
            throw new InvalidDataException("SG3D data length must be a multiple of twelve bytes.");

        var result = new GeoCoordinate[data.Length / 12];
        for (var i = 0; i < result.Length; i++)
        {
            var offset = i * 12;
            var y = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
            var x = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset + 4, 4));
            var z = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset + 8, 4));
            result[i] = new GeoCoordinate(x / (double)coordinateMultiplier,
                y / (double)coordinateMultiplier, z / (double)soundingMultiplier);
        }
        return result;
    }
}
