using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public enum S57IdentityEncoding
{
    Binary,
    Ascii
}

/// <summary>
/// Decodes the binary or ASCII S-57 representations of 0001, FRID and FOID
/// into the existing typed identity pipeline. This is intentionally limited
/// to the feature-record identity fields, not a general ISO 8211 binary decoder.
/// </summary>
public static class S57RawFeatureIdentityReader
{
    public static S57DecodedDataRecord Decode(
        S57DataRecord record, S57IdentityEncoding encoding = S57IdentityEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));

        var identity = DecodeFeatureRecordIdentity(record, encoding);
        var objectIdentifier = DecodeFoid(GetSingle(record, "FOID"), encoding);
        return new S57DecodedDataRecord(identity.Fields.Append(objectIdentifier).ToArray());
    }

    public static S57DecodedDataRecord DecodeFeatureRecordIdentity(
        S57DataRecord record, S57IdentityEncoding encoding = S57IdentityEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));
        var recordIdentifier = DecodeRecordIdentifier(GetSingle(record, "0001"), encoding);
        var featureIdentifier = DecodeFrid(GetSingle(record, "FRID"), encoding);
        return new S57DecodedDataRecord([recordIdentifier, featureIdentifier]);
    }

    private static S57DecodedField DecodeRecordIdentifier(Iso8211Field field, S57IdentityEncoding encoding)
    {
        if (encoding == S57IdentityEncoding.Binary)
        {
            var data = field.Data;
            if (data.Length != 5)
                throw new Iso8211Exception("Binary S-57 0001 must contain a one-byte RCNM and four-byte RCID.");
            return new S57DecodedField("0001",
            [
                Integer(data[0]),
                Integer(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4)))
            ]);
        }

        if (field.Data.Length != 12)
            throw new Iso8211Exception("ASCII S-57 0001 must contain 12 characters.");
        return new S57DecodedField("0001",
        [
            Text(Encoding.ASCII.GetString(field.Data, 0, 2)),
            Integer(ParseUnsigned(field.Data.AsSpan(2, 10), "0001.RCID"))
        ]);
    }

    private static S57DecodedField DecodeFrid(Iso8211Field field, S57IdentityEncoding encoding)
    {
        var data = field.Data;
        if (encoding == S57IdentityEncoding.Binary)
        {
            if (data.Length != 12)
                throw new Iso8211Exception("Binary S-57 FRID must contain exactly 12 bytes.");
            return new S57DecodedField("FRID",
            [
                Integer(data[0]),
                Integer(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4))),
                Integer(data[5]),
                Integer(data[6]),
                Integer(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(7, 2))),
                Integer(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(9, 2))),
                Integer(data[11])
            ]);
        }

        if (data.Length != 25)
            throw new Iso8211Exception("ASCII S-57 FRID must contain 25 characters.");
        var groupText = Encoding.ASCII.GetString(data, 13, 3);
        var group = string.IsNullOrWhiteSpace(groupText) ? 255 : ParseUnsigned(data.AsSpan(13, 3), "FRID.GRUP");
        return new S57DecodedField("FRID",
        [
            Text(Encoding.ASCII.GetString(data, 0, 2)),
            Integer(ParseUnsigned(data.AsSpan(2, 10), "FRID.RCID")),
            Text(Encoding.ASCII.GetString(data, 12, 1)),
            Integer(group),
            Integer(ParseUnsigned(data.AsSpan(16, 5), "FRID.OBJL")),
            Integer(ParseUnsigned(data.AsSpan(21, 3), "FRID.RVER")),
            Text(Encoding.ASCII.GetString(data, 24, 1))
        ]);
    }

    private static S57DecodedField DecodeFoid(Iso8211Field field, S57IdentityEncoding encoding)
    {
        var data = field.Data;
        if (encoding == S57IdentityEncoding.Binary)
        {
            if (data.Length != 8)
                throw new Iso8211Exception("Binary S-57 FOID must contain exactly 8 bytes.");
            return new S57DecodedField("FOID",
            [
                Integer(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0, 2))),
                Integer(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(2, 4))),
                Integer(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6, 2)))
            ]);
        }

        if (data.Length != 17)
            throw new Iso8211Exception("ASCII S-57 FOID must contain 17 characters.");
        return new S57DecodedField("FOID",
        [
            Text(Encoding.ASCII.GetString(data, 0, 2)),
            Integer(ParseUnsigned(data.AsSpan(2, 10), "FOID.FIDN")),
            Integer(ParseUnsigned(data.AsSpan(12, 5), "FOID.FIDS"))
        ]);
    }

    private static Iso8211Field GetSingle(S57DataRecord record, string tag)
    {
        var fields = record.FindFields(tag);
        if (fields.Count != 1)
            throw new Iso8211Exception($"S-57 feature record must contain exactly one {tag} field.");
        return fields[0];
    }

    private static long ParseUnsigned(ReadOnlySpan<byte> data, string name)
    {
        var text = Encoding.ASCII.GetString(data);
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new Iso8211Exception($"S-57 {name} must contain decimal digits.");
        return value;
    }

    private static S57DecodedValue Integer(long value) =>
        new(S57DecodedValueKind.Integer, value);

    private static S57DecodedValue Text(string value) =>
        new(S57DecodedValueKind.Text, value);
}
