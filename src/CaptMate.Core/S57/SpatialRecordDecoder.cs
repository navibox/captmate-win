using System.Buffers.Binary;

namespace CaptMate.Core.S57;

/// <summary>Decodes S-57 VRID and coordinate arrays from already extracted ISO 8211 fields.</summary>
public static class SpatialRecordDecoder
{
    public static SpatialRecordIdentifier DecodeVrid(ReadOnlySpan<byte> field)
    {
        // RCNM(1), RCID(4), RVER(2), RUIN(1), (RIND/COMT are record-type dependent).
        if (field.Length != 8)
            throw new InvalidDataException("VRID field must contain exactly eight bytes.");

        var name = field[0];
        var id = BinaryPrimitives.ReadUInt32BigEndian(field.Slice(1, 4));
        var version = BinaryPrimitives.ReadUInt16BigEndian(field.Slice(5, 2));
        var update = field[7];
        if (name is not (110 or 120 or 130 or 140))
            throw new InvalidDataException($"Unsupported VRID record name {name}.");

        var primitive = (SpatialRecordType)name;
        if (id == 0)
            throw new InvalidDataException("VRID record identifier cannot be zero.");
        if (version is < 1 or > 999)
            throw new InvalidDataException("VRID record version must be within 1..999.");
        if (update is < 1 or > 3)
            throw new InvalidDataException($"VRID update instruction {update} is invalid.");
        return new SpatialRecordIdentifier(name, id, version, update, primitive);
    }

    public static IReadOnlyList<FeatureSpatialReference> DecodeFeatureSpatialReferences(ReadOnlySpan<byte> data)
    {
        if (data.Length % 8 != 0)
            throw new InvalidDataException("FSPT reference array must contain eight-byte entries.");
        var result = new FeatureSpatialReference[data.Length / 8];
        for (var i = 0; i < result.Length; i++)
        {
            var item = data.Slice(i * 8, 8);
            var recordName = item[0];
            var recordId = BinaryPrimitives.ReadUInt32BigEndian(item.Slice(1, 4));
            ValidateSpatialReference(recordName, recordId, item[5], "FSPT");
            result[i] = new FeatureSpatialReference(recordName, recordId, item[5], item[6], item[7]);
        }
        return result;
    }

    private static void ValidateSpatialReference(byte recordName, uint recordId, byte orientation, string fieldName)
    {
        if (recordName is not (110 or 120 or 130 or 140))
            throw new InvalidDataException($"{fieldName} contains unsupported spatial record name {recordName}.");
        if (recordId == 0)
            throw new InvalidDataException($"{fieldName} record identifier cannot be zero.");
        if (orientation is not (1 or 2))
            throw new InvalidDataException($"{fieldName} orientation {orientation} is invalid.");
    }

    public static IReadOnlyList<SpatialNodeReference> DecodeConnectedNodeReferences(ReadOnlySpan<byte> data)
    {
        const int referenceLength = 9; // NAME(5) + ORNT + USAG + TOPI + MASK
        if (data.Length % referenceLength != 0)
            throw new InvalidDataException("VRPT node reference array must contain nine-byte entries.");
        var result = new SpatialNodeReference[data.Length / referenceLength];
        for (var i = 0; i < result.Length; i++)
        {
            var item = data.Slice(i * referenceLength, referenceLength);
            var recordName = item[0];
            var recordId = BinaryPrimitives.ReadUInt32BigEndian(item.Slice(1, 4));
            ValidateSpatialReference(recordName, recordId, item[5], "VRPT");
            result[i] = new SpatialNodeReference(recordName, recordId, item[5], item[6], item[7], item[8]);
        }
        return result;
    }
}
