using System.Buffers.Binary;

namespace CaptMate.Core.Enc;

public sealed record S57IndexedUpdateControl(
    S57RecordUpdateInstruction Instruction,
    uint Index,
    uint Count);

/// <summary>
/// Decodes S-57 FFPC, FSPC, VRPC and SGCC control fields. Indexes are retained
/// as the one-based values carried by S-57; callers apply the standard's
/// insert-before versus delete/modify-at-index semantics.
/// </summary>
public static class S57UpdateControlReader
{
    private static readonly HashSet<string> SupportedTags =
        new(StringComparer.Ordinal) { "FFPC", "FSPC", "VRPC", "SGCC" };

    public static S57IndexedUpdateControl ReadBinary(Iso8211Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!SupportedTags.Contains(field.Tag))
            throw new ArgumentException("Expected an S-57 update control field.", nameof(field));
        if (field.Data.Length != 9)
            throw new Iso8211Exception($"Binary S-57 {field.Tag} must contain a 9-byte instruction/index/count tuple.");

        var instruction = ReadInstruction(field.Data[0]);
        var index = BinaryPrimitives.ReadUInt32LittleEndian(field.Data.AsSpan(1, 4));
        var count = BinaryPrimitives.ReadUInt32LittleEndian(field.Data.AsSpan(5, 4));
        return Validate(field.Tag, instruction, index, count);
    }

    public static S57IndexedUpdateControl ReadAscii(
        Iso8211Field field, S57FieldDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(definition);
        if (!SupportedTags.Contains(field.Tag) ||
            !string.Equals(field.Tag, definition.Tag, StringComparison.Ordinal))
            throw new ArgumentException("The field and DDR definition must identify an S-57 update control field.", nameof(definition));

        var values = S57FormatControlDecoder.Decode(field, definition);
        if (values.Count != 3)
            throw new Iso8211Exception($"ASCII S-57 {field.Tag} must decode to instruction, index and count.");
        var instructionText = values[0].Kind == S57DecodedValueKind.Text
            ? values[0].Value as string
            : null;
        var instruction = instructionText switch
        {
            "I" => S57RecordUpdateInstruction.Insert,
            "D" => S57RecordUpdateInstruction.Delete,
            "M" => S57RecordUpdateInstruction.Modify,
            _ => throw new Iso8211Exception($"ASCII S-57 {field.Tag} has an invalid update instruction.")
        };
        var index = ReadPositiveInteger(values[1], field.Tag, "index");
        var count = ReadPositiveInteger(values[2], field.Tag, "count");
        return Validate(field.Tag, instruction, index, count);
    }

    public static IReadOnlyDictionary<string, S57IndexedUpdateControl> ReadBinaryControls(
        S57DataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var result = new Dictionary<string, S57IndexedUpdateControl>(StringComparer.Ordinal);
        foreach (var tag in SupportedTags)
        {
            var fields = record.FindFields(tag);
            if (fields.Count > 1)
                throw new Iso8211Exception($"S-57 update control field {tag} must not repeat within one record.");
            if (fields.Count == 1)
                result.Add(tag, ReadBinary(fields[0]));
        }
        return result;
    }

    private static uint ReadPositiveInteger(S57DecodedValue value, string tag, string name)
    {
        if (value.Kind != S57DecodedValueKind.Integer || value.Value is not long number ||
            number is < 1 or > uint.MaxValue)
            throw new Iso8211Exception($"ASCII S-57 {tag} {name} must be a positive 32-bit integer.");
        return (uint)number;
    }

    private static S57RecordUpdateInstruction ReadInstruction(byte value) => value switch
    {
        1 => S57RecordUpdateInstruction.Insert,
        2 => S57RecordUpdateInstruction.Delete,
        3 => S57RecordUpdateInstruction.Modify,
        _ => throw new Iso8211Exception($"Invalid S-57 update instruction code {value}.")
    };

    private static S57IndexedUpdateControl Validate(
        string tag, S57RecordUpdateInstruction instruction, uint index, uint count)
    {
        if (index == 0 || count == 0)
            throw new Iso8211Exception($"S-57 {tag} index and count must both be positive.");
        if ((ulong)index + count - 1 > uint.MaxValue)
            throw new Iso8211Exception($"S-57 {tag} index/count range overflows the supported index space.");
        return new S57IndexedUpdateControl(instruction, index, count);
    }
}
