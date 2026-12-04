namespace CaptMate.Core.Enc;

public enum S57FeaturePrimitive
{
    Point = 1,
    Line = 2,
    Area = 3,
    NoGeometry = 255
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
    string AgencyCode,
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

        var recordId = RequireInteger(values[1], "FRID.RCID", 1, 4_294_967_294L);
        var primitiveText = RequireText(values[2], "FRID.PRIM");
        var primitive = primitiveText switch
        {
            "P" => S57FeaturePrimitive.Point,
            "L" => S57FeaturePrimitive.Line,
            "A" => S57FeaturePrimitive.Area,
            "N" => S57FeaturePrimitive.NoGeometry,
            _ => throw new Iso8211Exception($"S-57 FRID.PRIM has unsupported value '{primitiveText}'.")
        };
        var group = RequireInteger(values[3], "FRID.GRUP", 1, 255);
        var objectClass = RequireInteger(values[4], "FRID.OBJL", 1, 65535);
        var version = RequireInteger(values[5], "FRID.RVER", 0, 999);
        var updateText = RequireText(values[6], "FRID.RUIN");
        var update = updateText switch
        {
            "I" => S57RecordUpdateInstruction.Insert,
            "D" => S57RecordUpdateInstruction.Delete,
            "M" => S57RecordUpdateInstruction.Modify,
            _ => throw new Iso8211Exception($"S-57 FRID.RUIN has unsupported value '{updateText}'.")
        };

        return new S57FeatureRecordIdentifier(recordName, recordId,
            primitive, (int)group, (int)objectClass,
            (int)version, update);
    }

    public static S57FeatureObjectIdentifier ReadFoid(S57DecodedDataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var values = GetSingleField(record, "FOID").Values;
        if (values.Count != 3)
            throw new Iso8211Exception("S-57 FOID must decode to exactly three values.");

        var agency = RequireText(values[0], "FOID.AGEN");
        if (agency.Length != 2 || agency.Any(character => character is < '0' or > 'Z' ||
            character is > '9' and < 'A'))
            throw new Iso8211Exception("S-57 FOID.AGEN must be a two-character uppercase alphanumeric code.");

        return new S57FeatureObjectIdentifier(
            agency,
            RequireInteger(values[1], "FOID.FIDN", 1, 4_294_967_294L),
            (int)RequireInteger(values[2], "FOID.FIDS", 1, 65_534));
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
