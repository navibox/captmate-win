namespace CaptMate.Core.Enc;

public enum S57AttributeSet
{
    Feature,
    National
}

public sealed record S57FeatureAttribute(
    S57AttributeSet Set,
    int Code,
    string? Value);

/// <summary>
/// A feature object assembled from its record identity, FRID/FOID identity
/// fields and ATTF/NATF attributes. Attribute values are retained as lexical
/// strings; catalogue-domain interpretation is deliberately a later stage.
/// </summary>
public sealed record S57FeatureObject(
    S57RecordIdentity RecordIdentifier,
    S57FeatureRecordIdentifier FeatureRecordIdentifier,
    S57FeatureObjectIdentifier FeatureIdentifier,
    IReadOnlyList<S57FeatureAttribute> Attributes,
    IReadOnlyList<S57FeatureAttribute> NationalAttributes)
{
    public S57FeaturePrimitive Primitive => FeatureRecordIdentifier.Primitive;
    public int ObjectClassCode => FeatureRecordIdentifier.ObjectClassCode;
}

/// <summary>
/// Decodes one S-57 ATTF/NATF field occurrence. ATTL is a two-byte
/// little-endian binary unsigned integer; ATVL is ASCII terminated by UT.
/// An empty ATVL is preserved as null (unknown/empty), not silently discarded.
/// </summary>
public static class S57AttributeFieldReader
{
    private const byte UnitTerminator = 0x1F;

    public static S57FeatureAttribute Read(Iso8211Field field, S57AttributeSet set)
    {
        ArgumentNullException.ThrowIfNull(field);
        var expectedTag = set == S57AttributeSet.Feature ? "ATTF" : "NATF";
        if (!string.Equals(field.Tag, expectedTag, StringComparison.Ordinal))
            throw new ArgumentException($"Expected an {expectedTag} field.", nameof(field));
        if (field.Data.Length < 3)
            throw new Iso8211Exception($"S-57 {expectedTag} field must contain a two-byte ATTL and an ATVL terminator.");

        var code = field.Data[0] | (field.Data[1] << 8);
        if (code == 0)
            throw new Iso8211Exception($"S-57 {expectedTag} ATTL code must be non-zero.");
        if (field.Data[^1] != UnitTerminator)
            throw new Iso8211Exception($"S-57 {expectedTag} ATVL must end with a unit terminator.");

        var valueBytes = field.Data.AsSpan(2, field.Data.Length - 3);
        foreach (var valueByte in valueBytes)
            if (valueByte < 0x20 || valueByte > 0x7E)
                throw new Iso8211Exception($"S-57 {expectedTag} ATVL contains non-printable or non-ASCII data.");

        var value = valueBytes.Length == 0 ? null : System.Text.Encoding.ASCII.GetString(valueBytes);
        return new S57FeatureAttribute(set, code, value);
    }
}

/// <summary>
/// Assembles a typed feature object from decoded identity fields and the
/// corresponding schema-validated raw record. The two inputs must describe
/// the same FE record; attribute catalogue/domain validation is not implied.
/// </summary>
public static class S57FeatureObjectReader
{
    public static S57FeatureObject Read(S57DecodedDataRecord decoded, S57DataRecord raw)
    {
        ArgumentNullException.ThrowIfNull(decoded);
        ArgumentNullException.ThrowIfNull(raw);

        var recordIdentity = S57RecordIdentityReader.Read(decoded);
        var frid = S57FeatureIdentityReader.ReadFrid(decoded);
        var foid = S57FeatureIdentityReader.ReadFoid(decoded);
        foreach (var requiredTag in new[] { "0001", "FRID", "FOID" })
            if (raw.FindFields(requiredTag).Count != 1)
                throw new Iso8211Exception($"S-57 feature record must contain exactly one raw {requiredTag} field.");
        if (recordIdentity.RecordName != frid.RecordName || recordIdentity.RecordId != frid.RecordId)
            throw new Iso8211Exception("S-57 0001 record identity does not match FRID RCNM/RCID.");
        if (!string.Equals(frid.RecordName, "FE", StringComparison.Ordinal))
            throw new Iso8211Exception("A feature object must use the FE feature-record name.");

        var attributes = ReadAttributes(raw, "ATTF", S57AttributeSet.Feature);
        var nationalAttributes = ReadAttributes(raw, "NATF", S57AttributeSet.National);
        return new S57FeatureObject(recordIdentity, frid, foid, attributes, nationalAttributes);
    }

    private static IReadOnlyList<S57FeatureAttribute> ReadAttributes(
        S57DataRecord record, string tag, S57AttributeSet set)
    {
        var fields = record.FindFields(tag);
        var attributes = fields.Select(field => S57AttributeFieldReader.Read(field, set)).ToArray();
        if (attributes.Select(attribute => attribute.Code).Distinct().Count() != attributes.Length)
            throw new Iso8211Exception($"S-57 feature record contains duplicate {tag} attribute codes.");
        return attributes;
    }
}
