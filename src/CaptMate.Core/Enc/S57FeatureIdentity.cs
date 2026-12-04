namespace CaptMate.Core.Enc;

public enum S57FeaturePrimitive
{
    Point = 1,
    Line = 2,
    Area = 3,
    NoGeometry = 4
}

public enum S57RecordUpdateInstruction
{
    Insert = 1,
    Delete = 2,
    Modify = 3
}

public sealed record S57FeatureRecordIdentifier(
    string RecordName,
    long RecordId,
    S57FeaturePrimitive Primitive,
    int Group,
    int ObjectClassCode,
    int RecordVersion,
    S57RecordUpdateInstruction UpdateInstruction);

public sealed record S57FeatureObjectIdentifier(
    int AgencyCode,
    long FeatureId,
    int SubdivisionCode);

/// <summary>
/// Extracts the S-57 FRID and FOID control fields from decoded feature records.
/// This is structural identity decoding only; OBJL is retained as a catalogue
/// code and is not translated into a feature-class name.
/// </summary>
public static class S57FeatureIdentityReader
{
    public static S57FeatureRecordIdentifier ReadFrid(S57DecodedDataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var values = GetSingleField(record, "FRID").Values;
        if (values.Count != 7)
            throw new Iso8211Exception("S-57 FRID must decode to exactly seven values.");

        var recordName = RequireText(values[0], "FRID.RCNM");
        if (recordName.Length != 2 || recordName.Any(character => character is < 'A' or > 'Z'))
            throw new Iso8211Exception("S-57 FRID.RCNM must be a two-character uppercase record name.");

        var recordId = RequireInteger(values[1], "FRID.RCID", 0, long.MaxValue);
        var primitiveValue = RequireInteger(values[2], "FRID.PRIM", 1, 4);
        var group = RequireInteger(values[3], "FRID.GRUP", 1, 4);
        var objectClass = RequireInteger(values[4], "FRID.OBJL", 0, 65535);
        var version = RequireInteger(values[5], "FRID.RVER", 0, 999);
        var update = RequireInteger(values[6], "FRID.RUIN", 1, 3);

        return new S57FeatureRecordIdentifier(recordName, recordId,
            (S57FeaturePrimitive)primitiveValue, (int)group, (int)objectClass,
            (int)version, (S57RecordUpdateInstruction)update);
    }

    public static S57FeatureObjectIdentifier ReadFoid(S57DecodedDataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var values = GetSingleField(record, "FOID").Values;
        if (values.Count != 3)
            throw new Iso8211Exception("S-57 FOID must decode to exactly three values.");

        return new S57FeatureObjectIdentifier(
            (int)RequireInteger(values[0], "FOID.AGEN", 0, 99999),
            RequireInteger(values[1], "FOID.FIDN", 0, long.MaxValue),
            (int)RequireInteger(values[2], "FOID.FIDS", 0, 9999));
    }

    private static S57DecodedField GetSingleField(S57DecodedDataRecord record, string tag)
    {
        var fields = record.FindFields(tag);
        if (fields.Count != 1)
            throw new Iso8211Exception($"S-57 feature record must contain exactly one {tag} field.");
        return fields[0];
    }

    private static string RequireText(S57DecodedValue value, string name)
    {
        if (value.Kind != S57DecodedValueKind.Text || value.Value is not string text || string.IsNullOrWhiteSpace(text))
            throw new Iso8211Exception($"S-57 {name} must be non-empty text.");
        return text;
    }

    private static long RequireInteger(S57DecodedValue value, string name, long minimum, long maximum)
    {
        if (value.Kind != S57DecodedValueKind.Integer || value.Value is not long number ||
            number < minimum || number > maximum)
            throw new Iso8211Exception($"S-57 {name} must be an integer in the range {minimum}..{maximum}.");
        return number;
    }
}
