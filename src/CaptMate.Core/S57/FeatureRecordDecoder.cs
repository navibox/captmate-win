using System.Buffers.Binary;

namespace CaptMate.Core.S57;

public static class FeatureRecordDecoder
{
    public static FeatureRecordIdentifier DecodeFrid(ReadOnlySpan<byte> data)
    {
        if (data.Length != 12)
            throw new InvalidDataException("FRID field must contain exactly twelve bytes.");
        var recordName = data[0];
        var recordId = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(1, 4));
        var updateInstruction = data[11];
        var recordVersion = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(9, 2));
        if (recordName != 100 || recordId == 0)
            throw new InvalidDataException("FRID record name or record identifier is invalid.");
        if (recordVersion is < 1 or > 999)
            throw new InvalidDataException("FRID record version must be within 1..999.");
        if (updateInstruction is < 1 or > 3)
            throw new InvalidDataException($"FRID update instruction {updateInstruction} is invalid.");
        return new FeatureRecordIdentifier(
            recordName,
            recordId,
            data[5],
            data[6],
            BinaryPrimitives.ReadUInt16BigEndian(data.Slice(7, 2)),
            recordVersion,
            updateInstruction);
    }

    public static FeatureObjectIdentifier DecodeFoid(ReadOnlySpan<byte> data)
    {
        if (data.Length != 8)
            throw new InvalidDataException("FOID field must contain exactly eight bytes.");
        return new FeatureObjectIdentifier(
            BinaryPrimitives.ReadUInt16BigEndian(data[..2]),
            BinaryPrimitives.ReadUInt32BigEndian(data.Slice(2, 4)),
            BinaryPrimitives.ReadUInt16BigEndian(data.Slice(6, 2)));
    }
}

public sealed record ChartDisplayParameters(int CoordinateMultiplier, int SoundingMultiplier)
{
    public static ChartDisplayParameters DecodeDspm(ReadOnlySpan<byte> data)
    {
        // RCNM/RCID, datums, CSCL, units and COUN precede COMF/SOMF.
        if (data.Length < 24)
            throw new InvalidDataException("DSPM field is truncated.");
        var coordinate = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
        var sounding = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
        if (coordinate <= 0 || sounding <= 0)
            throw new InvalidDataException("DSPM coordinate multipliers cannot be zero.");
        return new ChartDisplayParameters(coordinate, sounding);
    }
}
