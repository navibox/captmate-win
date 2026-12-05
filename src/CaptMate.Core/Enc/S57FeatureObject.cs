namespace CaptMate.Core.Enc;

public enum S57AttributeSet
{
    Feature,
    National,
    Spatial
}

public enum S57AttributeEncoding
{
    Binary,
    Ascii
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
    IReadOnlyList<S57FeatureAttribute> NationalAttributes,
    IReadOnlyList<S57FeatureSpatialPointer> SpatialPointers)
{
    public IReadOnlyList<S57FeatureFeaturePointer> FeaturePointers { get; init; } =
        Array.Empty<S57FeatureFeaturePointer>();
    public S57FeaturePrimitive Primitive => FeatureRecordIdentifier.Primitive;
    public int ObjectClassCode => FeatureRecordIdentifier.ObjectClassCode;
}

/// <summary>
/// Decodes one S-57 ATTF/NATF field occurrence. ATTL supports either the
/// two-byte little-endian binary form or five-digit ASCII form; ATVL is ASCII
/// terminated by UT. An empty ATVL is preserved as null, not discarded.
/// </summary>
public static class S57AttributeFieldReader
{
    private const byte UnitTerminator = 0x1F;

    public static S57FeatureAttribute Read(
        Iso8211Field field, S57AttributeSet set, S57AttributeEncoding encoding = S57AttributeEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!Enum.IsDefined(set))
            throw new ArgumentOutOfRangeException(nameof(set));
        var expectedTag = set == S57AttributeSet.Feature ? "ATTF" : "NATF";
        if (!string.Equals(field.Tag, expectedTag, StringComparison.Ordinal))
            throw new ArgumentException($"Expected an {expectedTag} field.", nameof(field));
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));
        var labelWidth = encoding == S57AttributeEncoding.Binary ? 2 : 5;
        if (field.Data.Length < labelWidth + 1)
            throw new Iso8211Exception($"S-57 {expectedTag} field is too short for its ATTL and ATVL terminator.");

        int code;
        if (encoding == S57AttributeEncoding.Binary)
        {
            code = field.Data[0] | (field.Data[1] << 8);
        }
        else
        {
            var label = System.Text.Encoding.ASCII.GetString(field.Data, 0, labelWidth);
            if (label.Any(character => character is < '0' or > '9') ||
                !int.TryParse(label, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out code))
                throw new Iso8211Exception($"S-57 {expectedTag} ASCII ATTL must contain five decimal digits.");
        }
        if (code is < 1 or > 65535)
            throw new Iso8211Exception($"S-57 {expectedTag} ATTL code must be in the range 1..65535.");
        if (field.Data[^1] != UnitTerminator)
            throw new Iso8211Exception($"S-57 {expectedTag} ATVL must end with a unit terminator.");

        var valueBytes = field.Data.AsSpan(labelWidth, field.Data.Length - labelWidth - 1);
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
    public static S57FeatureObject Read(
        S57DataRecord raw,
        S57IdentityEncoding identityEncoding = S57IdentityEncoding.Binary,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var decodedIdentity = S57RawFeatureIdentityReader.Decode(raw, identityEncoding);
        return Read(decodedIdentity, raw, attributeEncoding, pointerEncoding);
    }

    public static S57FeatureObject Read(
        S57DecodedDataRecord decoded, S57DataRecord raw,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(decoded);
        ArgumentNullException.ThrowIfNull(raw);

        var recordIdentity = S57RecordIdentityReader.Read(decoded);
        var frid = S57FeatureIdentityReader.ReadFrid(decoded);
        var foid = S57FeatureIdentityReader.ReadFoid(decoded);
        var supportedTags = new HashSet<string>(StringComparer.Ordinal)
            { "0001", "FRID", "FOID", "ATTF", "NATF", "FSPT", "FFPT" };
        foreach (var field in raw.Fields)
            if (!supportedTags.Contains(field.Tag))
                throw new NotSupportedException($"S-57 feature field '{field.Tag}' is not supported by the current feature-object model.");
        foreach (var requiredTag in new[] { "0001", "FRID", "FOID" })
            if (raw.FindFields(requiredTag).Count != 1)
                throw new Iso8211Exception($"S-57 feature record must contain exactly one raw {requiredTag} field.");
        if (recordIdentity.RecordName != frid.RecordName || recordIdentity.RecordId != frid.RecordId)
            throw new Iso8211Exception("S-57 0001 record identity does not match FRID RCNM/RCID.");
        if (!string.Equals(frid.RecordName, "FE", StringComparison.Ordinal))
            throw new Iso8211Exception("A feature object must use the FE feature-record name.");

        var attributes = ReadAttributes(raw, "ATTF", S57AttributeSet.Feature, attributeEncoding);
        var nationalAttributes = ReadAttributes(raw, "NATF", S57AttributeSet.National, attributeEncoding);
        var spatialPointers = raw.FindFields("FSPT")
            .Select(field => S57FeatureSpatialPointerReader.Read(field, pointerEncoding)).ToArray();
        var featurePointers = raw.FindFields("FFPT")
            .Select(field => S57FeatureFeaturePointerReader.Read(field, pointerEncoding)).ToArray();
        ValidateSpatialPointers(frid.Primitive, spatialPointers);
        var feature = new S57FeatureObject(
            recordIdentity, frid, foid, attributes, nationalAttributes, spatialPointers)
        {
            FeaturePointers = featurePointers
        };
        S57FeatureRelationshipValidator.Validate(feature);
        return feature;
    }

    private static void ValidateSpatialPointers(
        S57FeaturePrimitive primitive, IReadOnlyList<S57FeatureSpatialPointer> pointers)
    {
        if (primitive == S57FeaturePrimitive.NoGeometry && pointers.Count != 0)
            throw new Iso8211Exception("An S-57 feature with PRIM=N must not reference spatial records.");
        if (primitive == S57FeaturePrimitive.Point)
        {
            if (pointers.Count > 1)
                throw new Iso8211Exception("An S-57 point feature must not reference multiple spatial records.");
            if (pointers.Any(pointer =>
                pointer.Orientation != S57PointerOrientation.Null ||
                pointer.Usage != S57PointerUsage.Null ||
                pointer.Masking != S57PointerMasking.Null))
                throw new Iso8211Exception("S-57 point-feature FSPT indicators must all be null.");
        }
    }

    private static IReadOnlyList<S57FeatureAttribute> ReadAttributes(
        S57DataRecord record, string tag, S57AttributeSet set, S57AttributeEncoding encoding)
    {
        var fields = record.FindFields(tag);
        var attributes = fields.Select(field => S57AttributeFieldReader.Read(field, set, encoding)).ToArray();
        if (attributes.Select(attribute => attribute.Code).Distinct().Count() != attributes.Length)
            throw new Iso8211Exception($"S-57 feature record contains duplicate {tag} attribute codes.");
        return attributes;
    }
}
