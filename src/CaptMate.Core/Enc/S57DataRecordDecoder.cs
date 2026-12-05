namespace CaptMate.Core.Enc;

public sealed record S57DecodedField(string Tag, IReadOnlyList<S57DecodedValue> Values);

public sealed record S57DecodedDataRecord(IReadOnlyList<S57DecodedField> Fields)
{
    public IReadOnlyList<S57DecodedField> FindFields(string tag) =>
        Fields.Where(field => string.Equals(field.Tag, tag, StringComparison.Ordinal)).ToArray();
}

/// <summary>
/// Applies the supported ASCII format-control subset to every field in an
/// already schema-validated S-57 data record. This does not interpret S-57
/// feature attributes, object relationships, coordinates or geometry.
/// </summary>
public static class S57DataRecordDecoder
{
    public static S57DecodedDataRecord Decode(
        S57DataRecord record, S57DataDescriptiveRecord ddr)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ddr);

        var decoded = new List<S57DecodedField>(record.Fields.Count);
        foreach (var field in record.Fields)
        {
            var definition = ddr.FindField(field.Tag);
            if (definition is null)
                throw new Iso8211Exception($"S-57 field '{field.Tag}' has no DDR definition.");
            decoded.Add(new S57DecodedField(
                field.Tag, S57FormatControlDecoder.Decode(field, definition)));
        }
        return new S57DecodedDataRecord(decoded);
    }
}
