using System.Collections.ObjectModel;
using System.Globalization;

namespace CaptMate.Core.Enc;

public enum S57AttributeValueType
{
    Text,
    CodedString,
    Integer,
    Real,
    Enumeration,
    List
}

public enum S57ObjectClassCategory
{
    Meta,
    Cartographic,
    Geo,
    Collection
}

public enum S57AttributeInterpretationStatus
{
    Recognized,
    UnknownAttribute,
    NotAllowedForObjectClass,
    InvalidValue,
    MissingRequiredAttribute,
    UnknownObjectClass
}

public sealed record S57CatalogueReference(string Type, string Value);

public sealed record S57AttributeDefinition(
    S57AttributeSet Set,
    int Code,
    string Acronym,
    S57AttributeValueType ValueType,
    IReadOnlyDictionary<string, string>? EnumeratedValues = null,
    string? Label = null,
    string? Definition = null,
    string? MeasurementUnit = null,
    string? Format = null,
    string? MinimumValue = null,
    string? MaximumValue = null,
    string? AuthorizingAgency = null,
    IReadOnlyDictionary<string, string>? EnumeratedValueDefinitions = null,
    IReadOnlyDictionary<string, string>? EnumeratedValueAgencies = null,
    IReadOnlyList<S57CatalogueReference>? DefinitionReferences = null,
    IReadOnlyList<S57CatalogueReference>? DomainReferences = null);

public sealed record S57ObjectClassAttributeReference(
    S57AttributeSet Set,
    int Code,
    bool IsMandatory = false,
    string? AttributeGroup = null,
    string? AuthorizingAgency = null);

public sealed record S57ObjectClassDefinition(
    int Code,
    string Acronym,
    IReadOnlyList<S57ObjectClassAttributeReference> Attributes,
    string? Label = null,
    S57ObjectClassCategory? Category = null,
    string? Definition = null,
    string? AuthorizingAgency = null,
    IReadOnlyList<S57CatalogueReference>? References = null);

public sealed record S57InterpretedAttribute(
    S57AttributeSet Set,
    int Code,
    string? Acronym,
    string? RawValue,
    object? Value,
    string? DisplayValue,
    S57AttributeInterpretationStatus Status,
    string? Diagnostic);

public sealed record S57FeatureAttributeInterpretation(
    int ObjectClassCode,
    string? ObjectClassAcronym,
    IReadOnlyList<S57InterpretedAttribute> Attributes,
    IReadOnlyList<S57InterpretedAttribute> Diagnostics)
{
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>
/// Immutable S-57 object/attribute catalogue. Catalogue data is supplied by
/// an edition-matched IHO OCDD import or a trusted national catalogue; the
/// core never invents object or attribute codes.
/// </summary>
public sealed class S57AttributeCatalogue
{
    private readonly IReadOnlyDictionary<int, S57ObjectClassDefinition> _objects;
    private readonly IReadOnlyDictionary<(S57AttributeSet Set, int Code), S57AttributeDefinition> _attributes;

    public S57AttributeCatalogue(
        IEnumerable<S57ObjectClassDefinition> objectClasses,
        IEnumerable<S57AttributeDefinition> attributes)
    {
        ArgumentNullException.ThrowIfNull(objectClasses);
        ArgumentNullException.ThrowIfNull(attributes);

        var objectMap = new Dictionary<int, S57ObjectClassDefinition>();
        foreach (var item in objectClasses)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (item.Code is < 1 or > 65534 || string.IsNullOrWhiteSpace(item.Acronym) ||
                item.Attributes is null)
                throw new ArgumentException("S-57 object-class definitions require a valid code, acronym and attribute list.", nameof(objectClasses));
            var immutableObject = item with
            {
                Attributes = Array.AsReadOnly(item.Attributes.Select(attribute => attribute with { }).ToArray()),
                References = Array.AsReadOnly((item.References ?? Array.Empty<S57CatalogueReference>()).ToArray())
            };
            if (immutableObject.References.Any(reference => reference.Type.Length != 2 || string.IsNullOrWhiteSpace(reference.Value)))
                throw new ArgumentException($"S-57 object class {item.Code} contains an invalid catalogue reference.", nameof(objectClasses));
            if (!objectMap.TryAdd(item.Code, immutableObject))
                throw new ArgumentException($"Duplicate S-57 object-class code {item.Code}.", nameof(objectClasses));
            if (item.Attributes.Select(attribute => (attribute.Set, attribute.Code)).Distinct().Count() != item.Attributes.Count)
                throw new ArgumentException($"S-57 object class {item.Code} contains duplicate attribute references.", nameof(objectClasses));
            if (item.Attributes.Any(attribute => attribute.Code is < 1 or > 65534 || !Enum.IsDefined(attribute.Set) ||
                (attribute.AttributeGroup is not null && attribute.AttributeGroup is not ("A" or "B" or "C")) ||
                (attribute.AuthorizingAgency is not null && attribute.AuthorizingAgency.Length != 2)))
                throw new ArgumentException($"S-57 object class {item.Code} contains an invalid attribute reference.", nameof(objectClasses));
        }

        var attributeMap = new Dictionary<(S57AttributeSet Set, int Code), S57AttributeDefinition>();
        foreach (var item in attributes)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (!Enum.IsDefined(item.Set) || !Enum.IsDefined(item.ValueType) ||
                item.Code is < 1 or > 65534 || string.IsNullOrWhiteSpace(item.Acronym))
                throw new ArgumentException("S-57 attribute definitions require valid set, code, type and acronym.", nameof(attributes));
            if (item.ValueType is S57AttributeValueType.Enumeration or S57AttributeValueType.List &&
                (item.EnumeratedValues is null || item.EnumeratedValues.Count == 0 ||
                 item.EnumeratedValues.Any(pair => string.IsNullOrWhiteSpace(pair.Key) ||
                     string.IsNullOrWhiteSpace(pair.Value))))
                throw new ArgumentException($"Enumerated S-57 attribute {item.Acronym} requires a non-empty value domain.", nameof(attributes));
            if (item.ValueType is not (S57AttributeValueType.Enumeration or S57AttributeValueType.List) &&
                item.EnumeratedValues is { Count: > 0 })
                throw new ArgumentException($"Non-enumerated S-57 attribute {item.Acronym} cannot declare an enumeration domain.", nameof(attributes));
            if (item.ValueType == S57AttributeValueType.Integer &&
                ((!string.IsNullOrWhiteSpace(item.MinimumValue) && !long.TryParse(item.MinimumValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) ||
                 (!string.IsNullOrWhiteSpace(item.MaximumValue) && !long.TryParse(item.MaximumValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))))
                throw new ArgumentException($"Integer S-57 attribute {item.Acronym} has an invalid numeric range.", nameof(attributes));
            if (item.ValueType == S57AttributeValueType.Real &&
                ((!string.IsNullOrWhiteSpace(item.MinimumValue) && !decimal.TryParse(item.MinimumValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) ||
                 (!string.IsNullOrWhiteSpace(item.MaximumValue) && !decimal.TryParse(item.MaximumValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
                throw new ArgumentException($"Real S-57 attribute {item.Acronym} has an invalid numeric range.", nameof(attributes));
            var immutableAttribute = item with
            {
                EnumeratedValues = item.EnumeratedValues is null
                    ? null
                    : new ReadOnlyDictionary<string, string>(
                        new Dictionary<string, string>(item.EnumeratedValues, StringComparer.Ordinal)),
                EnumeratedValueDefinitions = item.EnumeratedValueDefinitions is null
                    ? null
                    : new ReadOnlyDictionary<string, string>(
                        new Dictionary<string, string>(item.EnumeratedValueDefinitions, StringComparer.Ordinal)),
                EnumeratedValueAgencies = item.EnumeratedValueAgencies is null
                    ? null
                    : new ReadOnlyDictionary<string, string>(
                        new Dictionary<string, string>(item.EnumeratedValueAgencies, StringComparer.Ordinal)),
                DefinitionReferences = Array.AsReadOnly((item.DefinitionReferences ?? Array.Empty<S57CatalogueReference>()).ToArray()),
                DomainReferences = Array.AsReadOnly((item.DomainReferences ?? Array.Empty<S57CatalogueReference>()).ToArray())
            };
            if (immutableAttribute.DefinitionReferences.Concat(immutableAttribute.DomainReferences)
                .Any(reference => reference.Type.Length != 2 || string.IsNullOrWhiteSpace(reference.Value)))
                throw new ArgumentException($"S-57 attribute {item.Acronym} contains an invalid catalogue reference.", nameof(attributes));
            if (!attributeMap.TryAdd((item.Set, item.Code), immutableAttribute))
                throw new ArgumentException($"Duplicate S-57 attribute definition {item.Set}/{item.Code}.", nameof(attributes));
        }

        foreach (var objectClass in objectMap.Values)
            foreach (var reference in objectClass.Attributes)
                if (!attributeMap.ContainsKey((reference.Set, reference.Code)))
                    throw new ArgumentException($"S-57 object class {objectClass.Code} references undefined attribute {reference.Set}/{reference.Code}.", nameof(objectClasses));

        _objects = objectMap;
        _attributes = attributeMap;
    }

    public S57ObjectClassDefinition? FindObjectClass(int code) =>
        _objects.TryGetValue(code, out var value) ? value : null;

    public S57AttributeDefinition? FindAttribute(S57AttributeSet set, int code) =>
        _attributes.TryGetValue((set, code), out var value) ? value : null;

    internal bool TryFindObjectClassAttribute(
        S57ObjectClassDefinition objectClass, S57AttributeSet set, int code,
        out S57ObjectClassAttributeReference reference)
    {
        var match = objectClass.Attributes.FirstOrDefault(item => item.Set == set && item.Code == code);
        reference = match!;
        return match is not null;
    }
}

/// <summary>
/// Interprets ATTF/NATF lexical values against a trusted catalogue and reports
/// unknown, disallowed, malformed and missing mandatory attributes separately.
/// No catalogue/domain value is inferred from the raw ENC data itself.
/// </summary>
public static class S57FeatureAttributeInterpreter
{
    private static bool IsWithinRange(long value, string? minimum, string? maximum) =>
        IsWithinRange((decimal)value, minimum, maximum);

    private static bool IsWithinRange(decimal value, string? minimum, string? maximum)
    {
        if (!string.IsNullOrWhiteSpace(minimum) &&
            decimal.TryParse(minimum, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
                NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var min) && value < min)
            return false;
        if (!string.IsNullOrWhiteSpace(maximum) &&
            decimal.TryParse(maximum, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
                NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var max) && value > max)
            return false;
        return true;
    }

    public static S57FeatureAttributeInterpretation Interpret(
        S57FeatureObject feature, S57AttributeCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(catalogue);

        var objectClass = catalogue.FindObjectClass(feature.ObjectClassCode);
        var interpreted = new List<S57InterpretedAttribute>();
        var diagnostics = new List<S57InterpretedAttribute>();
        var present = new HashSet<(S57AttributeSet Set, int Code)>();

        if (objectClass is null)
        {
            var unknownClass = new S57InterpretedAttribute(
                S57AttributeSet.Feature, 0, null, null, null, null,
                S57AttributeInterpretationStatus.UnknownObjectClass,
                $"Object class code {feature.ObjectClassCode} is absent from the loaded catalogue.");
            interpreted.Add(unknownClass);
            diagnostics.Add(unknownClass);
        }

        foreach (var attribute in feature.Attributes.Concat(feature.NationalAttributes))
        {
            present.Add((attribute.Set, attribute.Code));
            var definition = catalogue.FindAttribute(attribute.Set, attribute.Code);
            if (definition is null)
            {
                Add(S57AttributeInterpretationStatus.UnknownAttribute,
                    null, null, null, $"Attribute code {attribute.Code} is absent from the loaded catalogue.");
                continue;
            }
            if (objectClass is null ||
                !catalogue.TryFindObjectClassAttribute(objectClass, attribute.Set, attribute.Code, out _))
            {
                Add(S57AttributeInterpretationStatus.NotAllowedForObjectClass,
                    definition.Acronym, null, null,
                    $"Attribute {definition.Acronym} is not declared for object class {feature.ObjectClassCode}.");
                continue;
            }
            if (attribute.Value is null)
            {
                Add(S57AttributeInterpretationStatus.InvalidValue,
                    definition.Acronym, null, null, $"Attribute {definition.Acronym} has an empty value.");
                continue;
            }

            switch (definition.ValueType)
            {
                case S57AttributeValueType.Text:
                case S57AttributeValueType.CodedString:
                    Add(S57AttributeInterpretationStatus.Recognized,
                        definition.Acronym, attribute.Value, attribute.Value, null);
                    break;
                case S57AttributeValueType.Integer:
                    if (long.TryParse(attribute.Value, NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out var integer) &&
                        IsWithinRange(integer, definition.MinimumValue, definition.MaximumValue))
                        Add(S57AttributeInterpretationStatus.Recognized,
                            definition.Acronym, integer, integer, null);
                    else
                        Add(S57AttributeInterpretationStatus.InvalidValue,
                            definition.Acronym, null, null, $"Attribute {definition.Acronym} is not a valid integer or is outside its declared range.");
                    break;
                case S57AttributeValueType.Real:
                    if (decimal.TryParse(attribute.Value,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                        CultureInfo.InvariantCulture, out var real) &&
                        IsWithinRange(real, definition.MinimumValue, definition.MaximumValue))
                        Add(S57AttributeInterpretationStatus.Recognized,
                            definition.Acronym, real, real, null);
                    else
                        Add(S57AttributeInterpretationStatus.InvalidValue,
                            definition.Acronym, null, null, $"Attribute {definition.Acronym} is not a valid real number or is outside its declared range.");
                    break;
                case S57AttributeValueType.Enumeration:
                    if (definition.EnumeratedValues!.TryGetValue(attribute.Value, out var label))
                        Add(S57AttributeInterpretationStatus.Recognized,
                            definition.Acronym, attribute.Value, label, null);
                    else
                        Add(S57AttributeInterpretationStatus.InvalidValue,
                            definition.Acronym, null, null,
                            $"Value '{attribute.Value}' is outside the declared domain for {definition.Acronym}.");
                    break;
                case S57AttributeValueType.List:
                    var listValues = attribute.Value.Split(new[] { ',', '/' },
                        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (listValues.Length > 0 &&
                        listValues.All(value => definition.EnumeratedValues!.ContainsKey(value)))
                    {
                        var labels = listValues.Select(value => definition.EnumeratedValues![value]).ToArray();
                        Add(S57AttributeInterpretationStatus.Recognized,
                            definition.Acronym, Array.AsReadOnly(listValues), string.Join(", ", labels), null);
                    }
                    else
                    {
                        Add(S57AttributeInterpretationStatus.InvalidValue,
                            definition.Acronym, null, null,
                            $"One or more values in '{attribute.Value}' are outside the declared list domain for {definition.Acronym}.");
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(catalogue));
            }

            void Add(S57AttributeInterpretationStatus status, string? acronym,
                object? value, object? display, string? diagnostic)
            {
                var result = new S57InterpretedAttribute(attribute.Set, attribute.Code,
                    acronym, attribute.Value, value,
                    display is IFormattable formattable
                        ? formattable.ToString(null, CultureInfo.InvariantCulture)
                        : display?.ToString(),
                    status, diagnostic);
                interpreted.Add(result);
                if (status != S57AttributeInterpretationStatus.Recognized)
                    diagnostics.Add(result);
            }
        }

        if (objectClass is not null)
        {
            foreach (var required in objectClass.Attributes.Where(item => item.IsMandatory))
            {
                if (present.Contains((required.Set, required.Code)))
                    continue;
                var definition = catalogue.FindAttribute(required.Set, required.Code)!;
                var missing = new S57InterpretedAttribute(required.Set, required.Code,
                    definition.Acronym, null, null, null,
                    S57AttributeInterpretationStatus.MissingRequiredAttribute,
                    $"Mandatory attribute {definition.Acronym} is missing.");
                interpreted.Add(missing);
                diagnostics.Add(missing);
            }
        }

        return new S57FeatureAttributeInterpretation(feature.ObjectClassCode,
            objectClass?.Acronym, interpreted, diagnostics);
    }
}
