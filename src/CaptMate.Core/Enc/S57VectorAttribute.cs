namespace CaptMate.Core.Enc;

public sealed record S57VectorAttribute(int Code, string? Value);

/// <summary>
/// Decodes ATTV vector attributes using the same ATTL/ATVL wire layout as
/// feature attributes while retaining their distinct vector-record identity.
/// </summary>
public static class S57VectorAttributeReader
{
    public static S57VectorAttribute Read(
        Iso8211Field field, S57AttributeEncoding encoding = S57AttributeEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "ATTV")
            throw new ArgumentException("Expected an ATTV field.", nameof(field));
        var attribute = S57AttributeFieldReader.Read(
            new Iso8211Field("ATTF", field.Data), S57AttributeSet.Feature, encoding);
        return new S57VectorAttribute(attribute.Code, attribute.Value);
    }

    public static S57AttributeUpdate ReadUpdate(
        Iso8211Field field,
        S57AttributeEncoding encoding,
        S57LexicalLevel lexicalLevel)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "ATTV")
            throw new ArgumentException("Expected an ATTV field.", nameof(field));
        var update = S57AttributeUpdateReader.Read(
            new Iso8211Field("ATTF", field.Data),
            S57AttributeSet.Feature, encoding, lexicalLevel);
        return update with
        {
            Attribute = update.Attribute with { Set = S57AttributeSet.Feature }
        };
    }
}
