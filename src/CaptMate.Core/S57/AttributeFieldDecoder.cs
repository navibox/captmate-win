using System.Buffers.Binary;
using System.Text;

namespace CaptMate.Core.S57;

/// <summary>
/// Decodes S-57 ATTF/NATF attribute subfields. Each attribute starts with a
/// two-byte big-endian ATTL code and continues to the unit terminator (US, 0x1F).
/// The field terminator (FT, 0x1E) ends the field.
/// </summary>
public static class AttributeFieldDecoder
{
    private const byte UnitTerminator = 0x1F;
    private const byte FieldTerminator = 0x1E;

    public static IReadOnlyList<S57Attribute> DecodeAttf(
        ReadOnlySpan<byte> field, Encoding? textEncoding = null) =>
        Decode(field, "ATTF", textEncoding);

    public static IReadOnlyList<S57Attribute> DecodeNatf(
        ReadOnlySpan<byte> field, Encoding? textEncoding = null) =>
        Decode(field, "NATF", textEncoding);

    private static IReadOnlyList<S57Attribute> Decode(
        ReadOnlySpan<byte> field, string sourceTag, Encoding? textEncoding)
    {
        textEncoding ??= Encoding.Latin1;
        var result = new List<S57Attribute>();
        var offset = 0;

        while (offset < field.Length)
        {
            if (field[offset] == FieldTerminator)
            {
                offset++;
                EnsureOnlyTerminatorsRemain(field[offset..]);
                break;
            }

            if (field.Length - offset < sizeof(ushort))
                throw new InvalidDataException($"{sourceTag}: truncated ATTL code.");

            var code = BinaryPrimitives.ReadUInt16BigEndian(field.Slice(offset, 2));
            offset += sizeof(ushort);

            var valueStart = offset;
            while (offset < field.Length &&
                   field[offset] != UnitTerminator &&
                   field[offset] != FieldTerminator)
            {
                offset++;
            }

            var raw = field[valueStart..offset].ToArray();
            var value = textEncoding.GetString(raw).TrimEnd('\0', ' ');
            result.Add(new S57Attribute(code, value, sourceTag, raw));

            if (offset < field.Length && field[offset] == UnitTerminator)
            {
                offset++;
                continue;
            }

            if (offset < field.Length && field[offset] == FieldTerminator)
            {
                offset++;
                EnsureOnlyTerminatorsRemain(field[offset..]);
                break;
            }

            if (offset == field.Length)
                break;
        }

        return result;
    }

    private static void EnsureOnlyTerminatorsRemain(ReadOnlySpan<byte> remaining)
    {
        foreach (var value in remaining)
        {
            if (value is not (FieldTerminator or UnitTerminator or 0))
                throw new InvalidDataException("Unexpected data after S-57 field terminator.");
        }
    }
}
