using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public sealed record S57FeatureFeaturePointer(
    S57FeatureObjectIdentifier Target,
    byte RelationshipCode,
    string Comment);

/// <summary>
/// Decodes one FFPT long-name pointer, relationship indicator and optional
/// comment. Unknown non-zero relationship codes are retained because product
/// specifications may define additional values.
/// </summary>
public static class S57FeatureFeaturePointerReader
{
    public static S57FeatureFeaturePointer Read(
        Iso8211Field field, S57PointerEncoding encoding = S57PointerEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "FFPT")
            throw new ArgumentException("Expected an FFPT field.", nameof(field));
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));
        return encoding == S57PointerEncoding.Binary
            ? ReadBinary(field.Data)
            : ReadAscii(field.Data);
    }

    private static S57FeatureFeaturePointer ReadBinary(byte[] data)
    {
        if (data.Length < 9)
            throw new Iso8211Exception("Binary S-57 FFPT must contain an 8-byte LNAM and relationship indicator.");
        var agency = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0, 2));
        var featureId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(2, 4));
        var subdivision = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6, 2));
        var relationship = data[8];
        if (agency == 0 || featureId is 0 or uint.MaxValue ||
            subdivision is 0 or ushort.MaxValue || relationship == 0)
            throw new Iso8211Exception("Binary S-57 FFPT contains an invalid LNAM or relationship indicator.");
        var comment = ReadComment(data.AsSpan(9));
        return new S57FeatureFeaturePointer(
            new S57FeatureObjectIdentifier(
                agency.ToString(CultureInfo.InvariantCulture), featureId, subdivision),
            relationship, comment);
    }

    private static S57FeatureFeaturePointer ReadAscii(byte[] data)
    {
        if (data.Length < 18)
            throw new Iso8211Exception("ASCII S-57 FFPT must contain a 17-character LNAM and relationship indicator.");
        var agency = Encoding.ASCII.GetString(data, 0, 2);
        if (agency.Any(character => character is < '0' or > '9' and
            < 'A' or > 'Z'))
            throw new Iso8211Exception("ASCII S-57 FFPT AGEN must contain two alphanumeric characters.");
        if (!uint.TryParse(Encoding.ASCII.GetString(data, 2, 10),
            NumberStyles.None, CultureInfo.InvariantCulture, out var featureId) ||
            featureId is 0 or uint.MaxValue)
            throw new Iso8211Exception("ASCII S-57 FFPT FIDN must contain ten decimal digits in range.");
        if (!ushort.TryParse(Encoding.ASCII.GetString(data, 12, 5),
            NumberStyles.None, CultureInfo.InvariantCulture, out var subdivision) ||
            subdivision is 0 or ushort.MaxValue)
            throw new Iso8211Exception("ASCII S-57 FFPT FIDS must contain five decimal digits in range.");
        var relationship = data[17];
        if (relationship < 0x20 || relationship > 0x7E)
            throw new Iso8211Exception("ASCII S-57 FFPT RIND must be a printable character.");
        var comment = ReadComment(data.AsSpan(18));
        return new S57FeatureFeaturePointer(
            new S57FeatureObjectIdentifier(agency, featureId, subdivision),
            relationship, comment);
    }

    private static string ReadComment(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
            if (value < 0x20 || value > 0x7E)
                throw new Iso8211Exception("S-57 FFPT COMT contains non-printable or non-ASCII data.");
        return bytes.Length == 0 ? string.Empty : Encoding.ASCII.GetString(bytes);
    }
}

public static class S57FeatureRelationshipValidator
{
    public static void Validate(S57FeatureObject feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (feature.FeaturePointers.Any(pointer => pointer.Target == feature.FeatureIdentifier))
            throw new Iso8211Exception("An S-57 feature must not contain an FFPT pointer to itself.");

        if (feature.Primitive != S57FeaturePrimitive.NoGeometry ||
            feature.FeaturePointers.Count == 0)
            return;
        if (feature.FeaturePointers.Count < 2)
            throw new Iso8211Exception("An S-57 collection feature must reference at least two feature objects.");

        var relationships = feature.FeaturePointers
            .Select(pointer => pointer.RelationshipCode).ToArray();
        if (relationships.All(code => code == 3))
            return;
        if (relationships.Count(code => code == 1) == 1 &&
            relationships.All(code => code is 1 or 2))
            return;
        throw new Iso8211Exception("S-57 collection FFPT relationships must be one master with slaves, or all peers.");
    }
}
