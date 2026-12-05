namespace CaptMate.Core.Enc;

public sealed record S57RecordIdentity(string RecordName, long RecordId);

/// <summary>
/// Reads the decoded 0001 record identifier. The S-57 ASCII representation
/// uses a two-character RCNM; the binary representation uses its numeric code.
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
            values[1].Kind != S57DecodedValueKind.Integer ||
            values[1].Value is not long id || id < 1 || id > 4_294_967_294L)
            throw new Iso8211Exception("The decoded 0001 field must contain a valid record name and an RCID in the S-57 range.");
        var name = values[0].Kind switch
        {
            S57DecodedValueKind.Text when values[0].Value is string text &&
                text.Length == 2 && text.All(character => character is >= 'A' and <= 'Z') => text,
            S57DecodedValueKind.Integer when values[0].Value is long code && code == 100 => "FE",
            _ => throw new Iso8211Exception("The decoded 0001 RCNM must identify a valid S-57 record name.")
        };
        return new S57RecordIdentity(name, id);
    }
}
