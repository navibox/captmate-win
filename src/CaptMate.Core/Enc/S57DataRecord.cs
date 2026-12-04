namespace CaptMate.Core.Enc;

public sealed record S57DataRecord(IReadOnlyList<Iso8211Field> Fields)
{
    public Iso8211Field RecordIdentifier => Fields[0];
    public IReadOnlyList<Iso8211Field> FindFields(string tag) =>
        Fields.Where(field => string.Equals(field.Tag, tag, StringComparison.Ordinal)).ToArray();
}

/// <summary>
/// Validates an S-57 data record against its DDR field catalogue. Field bytes
/// remain raw; format-control interpretation and semantic decoding are separate
/// stages and are not implied by this structural validation.
/// </summary>
public static class S57DataRecordReader
{
    public static S57DataRecord Read(Iso8211Record record, S57DataDescriptiveRecord ddr)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ddr);

        if (record.LeaderIdentifier != 'D')
            throw new Iso8211Exception("The ISO 8211 record is not an S-57 data record.");
        if (record.InterchangeLevel != ' ')
            throw new Iso8211Exception("S-57 data-record interchange level must be blank.");
        if (record.FieldControlLength != 0)
            throw new Iso8211Exception("S-57 data-record field control length must be 00.");
        if (record.Fields.Count == 0 || record.Fields[0].Tag != "0001")
            throw new Iso8211Exception("An S-57 data record must begin with the 0001 record identifier field.");

        var definitions = ddr.FieldDefinitions
            .Select((definition, index) => (definition.Tag, index))
            .ToDictionary(item => item.Tag, item => item.index, StringComparer.Ordinal);

        var previousIndex = -1;
        foreach (var field in record.Fields)
        {
            if (!definitions.TryGetValue(field.Tag, out var currentIndex))
                throw new Iso8211Exception($"S-57 data record contains field '{field.Tag}' not declared in its DDR.");
            if (currentIndex < previousIndex)
                throw new Iso8211Exception("S-57 data-record fields do not follow the DDR preorder sequence.");
            previousIndex = currentIndex;
        }

        return new S57DataRecord(record.Fields.ToArray());
    }
}
