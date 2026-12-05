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

        var recordName = ReadRecordName(values[0], "FRID.RCNM");
        var recordId = RequireInteger(values[1], "FRID.RCID", 1, 4_294_967_294L);
        var primitive = ReadPrimitive(values[2]);
        var group = RequireInteger(values[3], "FRID.GRUP", 1, 255);
        var objectClass = RequireInteger(values[4], "FRID.OBJL", 1, 65535);
        var version = RequireInteger(values[5], "FRID.RVER", 0, 999);
        var update = ReadUpdateInstruction(values[6]);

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

        var agency = values[0].Kind switch
        {
            S57DecodedValueKind.Text when values[0].Value is string text &&
                text.Length == 2 && text.All(character =>
                    character is >= '0' and <= '9' or >= 'A' and <= 'Z') => text,
            S57DecodedValueKind.Integer when values[0].Value is long number &&
                number is >= 0 and <= 65535 => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new Iso8211Exception("S-57 FOID.AGEN must be a two-character ASCII code or a 16-bit unsigned binary code.")
        };

        return new S57FeatureObjectIdentifier(
            agency,
            RequireInteger(values[1], "FOID.FIDN", 1, 4_294_967_294L),
            (int)RequireInteger(values[2], "FOID.FIDS", 1, 65_534));
    }

    private static string ReadRecordName(S57DecodedValue value, string name)
    {
        if (value.Kind == S57DecodedValueKind.Text && value.Value is string text &&
            text.Length == 2 && text.All(character => character is >= 'A' and <= 'Z'))
            return text;
        if (value.Kind == S57DecodedValueKind.Integer && value.Value is long code && code == 100)
            return "FE";
        throw new Iso8211Exception($"S-57 {name} must identify the FE feature record.");
    }

    private static S57FeaturePrimitive ReadPrimitive(S57DecodedValue value)
    {
        var code = value.Kind switch
        {
            S57DecodedValueKind.Text when value.Value is string text => text switch
            {
                "P" => 1L, "L" => 2L, "A" => 3L, "N" => 255L, _ => -1L
            },
            S57DecodedValueKind.Integer when value.Value is long number => number,
            _ => -1L
        };
        return code switch
        {
            1 => S57FeaturePrimitive.Point,
            2 => S57FeaturePrimitive.Line,
            3 => S57FeaturePrimitive.Area,
            255 => S57FeaturePrimitive.NoGeometry,
            _ => throw new Iso8211Exception("S-57 FRID.PRIM has an unsupported value.")
        };
    }

    private static S57RecordUpdateInstruction ReadUpdateInstruction(S57DecodedValue value)
    {
        var code = value.Kind switch
        {
            S57DecodedValueKind.Text when value.Value is string text => text switch
            {
                "I" => 1L, "D" => 2L, "M" => 3L, _ => -1L
            },
            S57DecodedValueKind.Integer when value.Value is long number => number,
            _ => -1L
        };
        return code switch
        {
            1 => S57RecordUpdateInstruction.Insert,
            2 => S57RecordUpdateInstruction.Delete,
            3 => S57RecordUpdateInstruction.Modify,
            _ => throw new Iso8211Exception("S-57 FRID.RUIN has an unsupported value.")
        };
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
