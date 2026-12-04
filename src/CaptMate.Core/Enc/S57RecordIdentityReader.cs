namespace CaptMate.Core.Enc;

public sealed record S57RecordIdentity(string RecordName, long RecordId);

/// <summary>
/// Reads the two values in the decoded 0001 record-identifier field.
/// Their representation is taken from the DDR; no S-57 object semantics
/// are inferred from the identifier values.
/// </summary>
public static class S57RecordIdentityReader
{
    public static S57RecordIdentity Read(S57DecodedDataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var matches = record.FindFields("0001");
        if (matches.Count != 1)
            throw new Iso8211Exception("A decoded S-57 record must contain exactly one 0001 identifier field.");
        var values = matches[0].Values;
        if (values.Count != 2 ||
            values[0].Kind != S57DecodedValueKind.Text ||
            values[0].Value is not string name || string.IsNullOrWhiteSpace(name) ||
            values[1].Kind != S57DecodedValueKind.Integer ||
            values[1].Value is not long id || id < 0)
            throw new Iso8211Exception("The decoded 0001 field must contain a non-empty text record name and a non-negative integer record ID.");
        return new S57RecordIdentity(name, id);
    }
}
