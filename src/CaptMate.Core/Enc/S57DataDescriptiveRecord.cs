using System.Text;

namespace CaptMate.Core.Enc;

public sealed record S57FieldTagPair(string ParentTag, string ChildTag);

public sealed record S57FieldDefinition(
    string Tag,
    char DataStructureCode,
    char DataTypeCode,
    string AuxiliaryControls,
    string PrintableGraphics,
    string EscapeSequence,
    string Name,
    string ArrayDescriptor,
    string FormatControls);

public sealed record S57DataDescriptiveRecord(
    IReadOnlyList<S57FieldTagPair> FieldTagPairs,
    IReadOnlyList<S57FieldDefinition> FieldDefinitions)
{
    public S57FieldDefinition? FindField(string tag) =>
        FieldDefinitions.FirstOrDefault(field => string.Equals(field.Tag, tag, StringComparison.Ordinal));
}

/// <summary>
/// Reads the S-57 profile of an ISO 8211 DDR. This parses field descriptors
/// and the field-control hierarchy only; it does not decode data records.
/// </summary>
public static class S57DataDescriptiveRecordReader
{
    private const byte UnitTerminator = 0x1F;

    public static S57DataDescriptiveRecord Read(Iso8211Record record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!record.IsDataDescriptiveRecord)
            throw new Iso8211Exception("The ISO 8211 record is not a data descriptive record.");
        if (record.InterchangeLevel != '3')
            throw new Iso8211Exception("S-57 DDR interchange level must be 3.");
        if (record.FieldControlLength != 9)
            throw new Iso8211Exception("S-57 DDR field control length must be 09.");
        if (record.Fields.Count == 0 || record.Fields[0].Tag != "0000")
            throw new Iso8211Exception("The S-57 DDR must begin with the 0000 field control field.");
        if (record.Fields.Count(field => field.Tag == "0000") != 1)
            throw new Iso8211Exception("The S-57 DDR must contain exactly one 0000 field control field.");

        var pairs = ReadFieldTagPairs(record.Fields[0].Data);
        var definitions = new List<S57FieldDefinition>();
        var tags = new HashSet<string>(StringComparer.Ordinal);

        foreach (var field in record.Fields.Skip(1))
        {
            if (!tags.Add(field.Tag))
                throw new Iso8211Exception($"S-57 DDR contains duplicate field definition '{field.Tag}'.");
            definitions.Add(ReadDefinition(field));
        }

        var knownTags = definitions.Select(item => item.Tag).Append("0000").ToHashSet(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            if (!knownTags.Contains(pair.ParentTag) || !knownTags.Contains(pair.ChildTag))
                throw new Iso8211Exception(
                    $"S-57 field hierarchy references an undefined tag '{pair.ParentTag}' or '{pair.ChildTag}'.");
        }

        return new S57DataDescriptiveRecord(pairs, definitions);
    }

    private static IReadOnlyList<S57FieldTagPair> ReadFieldTagPairs(byte[] data)
    {
        const string expectedControls = "0000;&   ";
        if (data.Length < 10 ||
            !Encoding.ASCII.GetString(data, 0, 9).Equals(expectedControls, StringComparison.Ordinal) ||
            data[9] != UnitTerminator)
            throw new Iso8211Exception("S-57 0000 field control field has invalid controls or delimiter.");

        var hierarchy = Encoding.ASCII.GetString(data, 10, data.Length - 10);
        if (hierarchy.Length % 8 != 0)
            throw new Iso8211Exception("S-57 field hierarchy must contain contiguous 8-character tag pairs.");

        var pairs = new List<S57FieldTagPair>();
        for (var offset = 0; offset < hierarchy.Length; offset += 8)
        {
            var parent = hierarchy.Substring(offset, 4);
            var child = hierarchy.Substring(offset + 4, 4);
            if (!IsTag(parent) || !IsTag(child))
                throw new Iso8211Exception("S-57 field hierarchy contains an invalid tag.");
            pairs.Add(new S57FieldTagPair(parent, child));
        }
        return pairs;
    }

    private static S57FieldDefinition ReadDefinition(Iso8211Field field)
    {
        var data = field.Data;
        if (data.Length < 12)
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' is too short.");

        var controls = Encoding.ASCII.GetString(data, 0, 9);
        var structure = controls[0];
        var type = controls[1];
        if (structure is not ('0' or '1' or '2' or '3') ||
            type is not ('0' or '1' or '5' or '6'))
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' has unsupported field controls.");
        if (structure == '0' && field.Tag != "0001")
            throw new Iso8211Exception($"S-57 elementary structure is only valid for the 0001 record identifier field.");
        if (controls.Substring(2, 2) != "00" || controls.Substring(4, 2) != ";&")
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' has invalid auxiliary or printable controls.");

        var nameStart = 9;
        var nameEnd = Array.IndexOf(data, UnitTerminator, nameStart);
        if (nameEnd < 0)
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' is missing the field-name unit terminator.");
        var descriptorEnd = Array.IndexOf(data, UnitTerminator, nameEnd + 1);
        if (descriptorEnd < 0)
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' is missing the array-descriptor unit terminator.");

        var name = Encoding.ASCII.GetString(data, nameStart, nameEnd - nameStart).Trim();
        var arrayDescriptor = Encoding.ASCII.GetString(data, nameEnd + 1, descriptorEnd - nameEnd - 1);
        var formatControls = Encoding.ASCII.GetString(data, descriptorEnd + 1, data.Length - descriptorEnd - 1);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(formatControls))
            throw new Iso8211Exception($"S-57 DDR field '{field.Tag}' must include a name and format controls.");
        if (!IsTag(field.Tag))
            throw new Iso8211Exception($"S-57 DDR contains invalid field tag '{field.Tag}'.");

        return new S57FieldDefinition(field.Tag, structure, type,
            controls.Substring(2, 2), controls.Substring(4, 2), controls.Substring(6, 3),
            name, arrayDescriptor, formatControls);
    }

    private static bool IsTag(string value) =>
        value.Length == 4 && value.All(character =>
            character is >= '0' and <= '9' or >= 'A' and <= 'Z');
}
