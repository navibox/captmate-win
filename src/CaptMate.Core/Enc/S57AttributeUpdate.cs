namespace CaptMate.Core.Enc;

public enum S57LexicalLevel
{
    Level0 = 0,
    Level1 = 1,
    Level2 = 2
}

public sealed record S57AttributeUpdate(
    S57FeatureAttribute Attribute,
    bool Delete);

/// <summary>
/// Reads update-form ATTF/NATF values and recognizes the S-57 lexical-level
/// delete marker without confusing an empty attribute value with deletion.
/// </summary>
public static class S57AttributeUpdateReader
{
    private const byte UnitTerminator = 0x1F;
    private const byte DeleteCharacter = 0x7F;

    public static S57AttributeUpdate Read(
        Iso8211Field field,
        S57AttributeSet set,
        S57AttributeEncoding encoding,
        S57LexicalLevel lexicalLevel)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!Enum.IsDefined(lexicalLevel))
            throw new ArgumentOutOfRangeException(nameof(lexicalLevel));
        var expectedTag = set == S57AttributeSet.Feature ? "ATTF" : "NATF";
        if (!string.Equals(field.Tag, expectedTag, StringComparison.Ordinal))
            throw new ArgumentException($"Expected an {expectedTag} field.", nameof(field));
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));

        var labelWidth = encoding == S57AttributeEncoding.Binary ? 2 : 5;
        var markerLength = lexicalLevel == S57LexicalLevel.Level2 ? 2 : 1;
        if (field.Data.Length < labelWidth + 1)
            throw new Iso8211Exception($"S-57 {expectedTag} update field is too short.");
        if (field.Data[^1] != UnitTerminator)
            throw new Iso8211Exception($"S-57 {expectedTag} update ATVL must end with a unit terminator.");

        var value = field.Data.AsSpan(labelWidth, field.Data.Length - labelWidth - 1);
        var isDelete = lexicalLevel == S57LexicalLevel.Level2
            ? value.Length == markerLength && value[0] == 0 && value[1] == DeleteCharacter
            : value.Length == markerLength && value[0] == DeleteCharacter;
        if (isDelete)
        {
            // Reuse the regular reader for strict ATTL decoding without
            // exposing the control character as an ordinary attribute value.
            var empty = new byte[labelWidth + 1];
            field.Data.AsSpan(0, labelWidth).CopyTo(empty);
            empty[^1] = UnitTerminator;
            var attribute = S57AttributeFieldReader.Read(
                new Iso8211Field(field.Tag, empty), set, encoding);
            return new S57AttributeUpdate(attribute, Delete: true);
        }

        return new S57AttributeUpdate(
            S57AttributeFieldReader.Read(field, set, encoding), Delete: false);
    }
}
