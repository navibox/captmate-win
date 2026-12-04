using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public sealed record S57ObjectCatalogueImportResult(
    string Edition, S57AttributeCatalogue Catalogue, int ObjectClassCount, int AttributeCount);

/// <summary>
/// Imports the ASCII ISO 8211 IHO Object Catalogue Data Dictionary exchange
/// set (IHOOCDD.031) using the S-57 Appendix B.2 application profile.
/// The source file is supplied by the caller; no catalogue codes are embedded.
/// </summary>
public static class S57ObjectCatalogueReader
{
    public const string Edition031FileName = "IHOOCDD.031";

    private sealed record ObjectDefinition(int Code, string Acronym, string Label,
        S57ObjectClassCategory Category, string Definition, string Agency,
        IReadOnlyList<S57CatalogueReference> References);
    private sealed record AttributeDefinition(int Code, S57AttributeSet Set, string Acronym,
        string Label, string Definition, string Agency,
        IReadOnlyList<S57CatalogueReference> References);
    private sealed record DomainDefinition(int AttributeCode, string Type, string Unit,
        string Format, string Agency, IReadOnlyList<(string Kind, string Value, string Description, string Definition, string Agency)> Values,
        IReadOnlyList<S57CatalogueReference> References);

    public static S57ObjectCatalogueImportResult Read(Stream stream, string fileName, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!string.Equals(Path.GetFileName(fileName), Edition031FileName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"The S-57 edition 3.1 object catalogue file must be named {Edition031FileName}.", nameof(fileName));

        using var reader = new Iso8211Reader(stream, leaveOpen);
        var ddrRecord = reader.ReadNext() ?? throw new Iso8211Exception("IHO OCDD file is empty.");
        var ddr = S57DataDescriptiveRecordReader.Read(ddrRecord);
        var objects = new Dictionary<int, ObjectDefinition>();
        var attributes = new Dictionary<(S57AttributeSet Set, int Code), AttributeDefinition>();
        var domains = new Dictionary<int, DomainDefinition>();
        var schemas = new Dictionary<int, List<S57ObjectClassAttributeReference>>();
        var recordIds = new HashSet<(string Name, long Id)>();
        var phase = 0;
        var recordCount = 0;

        while (reader.ReadNext() is { } raw)
        {
            var data = S57DataRecordReader.Read(raw, ddr);
            if (data.Fields.Any(field => field.Data.Any(value => value > 0x7F)))
                throw new Iso8211Exception("IHO OCDD Edition 3.1 permits ASCII data only.");
            var (name, id) = ReadRecordIdentity(data.RecordIdentifier);
            if (!recordIds.Add((name, id)))
                throw new Iso8211Exception($"Duplicate IHO OCDD record identity {name}/{id}.");
            recordCount++;
            switch (name)
            {
                case "ID":
                    if (phase != 0) throw new Iso8211Exception("OCDD definition records must precede all domain and schema records.");
                    ReadDefinitionRecord(data, ddr, objects, attributes);
                    break;
                case "IO":
                    if (phase > 1) throw new Iso8211Exception("OCDD domain records must precede schema records.");
                    phase = 1;
                    ReadDomainRecord(data, ddr, domains);
                    break;
                case "IS":
                    phase = 2;
                    ReadSchemaRecord(data, ddr, schemas);
                    break;
                default:
                    throw new Iso8211Exception($"Unsupported IHO OCDD record name '{name}'.");
            }
        }
        if (recordCount == 0 || objects.Count == 0 || attributes.Count == 0)
            throw new Iso8211Exception("IHO OCDD file must contain object and attribute definition records.");

        if (domains.Keys.Any(code => !attributes.Keys.Any(attribute => attribute.Code == code)))
            throw new Iso8211Exception("OCDD contains a domain record for an undefined attribute code.");
        if (schemas.Keys.Any(code => !objects.ContainsKey(code)))
            throw new Iso8211Exception("OCDD contains a schema record for an undefined object class.");

        var attributeDefinitions = new List<S57AttributeDefinition>(attributes.Count);
        foreach (var attribute in attributes.Values)
        {
            if (!domains.TryGetValue(attribute.Code, out var domain))
                throw new Iso8211Exception($"OCDD attribute {attribute.Acronym} ({attribute.Code}) has no DDDI domain definition.");
            var valueType = domain.Type switch
            {
                "E" => S57AttributeValueType.Enumeration,
                "L" => S57AttributeValueType.List,
                "F" => S57AttributeValueType.Real,
                "I" => S57AttributeValueType.Integer,
                "A" => S57AttributeValueType.CodedString,
                "S" => S57AttributeValueType.Text,
                _ => throw new Iso8211Exception($"OCDD attribute {attribute.Acronym} has unknown ATDO '{domain.Type}'.")
            };
            if (domain.Values.Count(value => value.Kind == "N") > 1 ||
                domain.Values.Count(value => value.Kind == "M") > 1)
                throw new Iso8211Exception($"OCDD attribute {attribute.Acronym} has duplicate minimum or maximum domain bounds.");
            var valueEntries = domain.Values.Where(value => value.Kind == "V").ToArray();
            if (valueEntries.Select(value => value.Value).Distinct(StringComparer.Ordinal).Count() != valueEntries.Length)
                throw new Iso8211Exception($"OCDD attribute {attribute.Acronym} has duplicate enumerated domain values.");
            var enumValues = valueType is S57AttributeValueType.Enumeration or S57AttributeValueType.List
                ? valueEntries.ToDictionary(value => value.Value,
                    value => string.IsNullOrWhiteSpace(value.Description) ? value.Value : value.Description, StringComparer.Ordinal)
                : null;
            var enumDefinitions = valueType is S57AttributeValueType.Enumeration or S57AttributeValueType.List
                ? valueEntries.ToDictionary(value => value.Value, value => value.Definition, StringComparer.Ordinal)
                : null;
            var enumAgencies = valueType is S57AttributeValueType.Enumeration or S57AttributeValueType.List
                ? valueEntries.ToDictionary(value => value.Value, value => value.Agency, StringComparer.Ordinal)
                : null;
            if (valueType is S57AttributeValueType.Enumeration or S57AttributeValueType.List &&
                (enumValues is null || enumValues.Count == 0))
                throw new Iso8211Exception($"OCDD attribute {attribute.Acronym} has no enumerated domain values.");
            var minimum = domain.Values.SingleOrDefault(value => value.Kind == "N").Value;
            var maximum = domain.Values.SingleOrDefault(value => value.Kind == "M").Value;
            if (valueType == S57AttributeValueType.Integer &&
                ((!string.IsNullOrEmpty(minimum) && !long.TryParse(minimum, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) ||
                 (!string.IsNullOrEmpty(maximum) && !long.TryParse(maximum, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))))
                throw new Iso8211Exception($"OCDD integer attribute {attribute.Acronym} has an invalid numeric range.");
            if (valueType == S57AttributeValueType.Real &&
                ((!string.IsNullOrEmpty(minimum) && !decimal.TryParse(minimum, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) ||
                 (!string.IsNullOrEmpty(maximum) && !decimal.TryParse(maximum, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
                throw new Iso8211Exception($"OCDD real attribute {attribute.Acronym} has an invalid numeric range.");
            attributeDefinitions.Add(new S57AttributeDefinition(attribute.Set, attribute.Code,
                attribute.Acronym, valueType, enumValues, attribute.Label, attribute.Definition,
                domain.Unit, domain.Format, minimum, maximum, attribute.Agency,
                enumDefinitions, enumAgencies, attribute.References, domain.References));
        }

        var objectDefinitions = new List<S57ObjectClassDefinition>(objects.Count);
        foreach (var item in objects.Values)
        {
            var references = schemas.TryGetValue(item.Code, out var schema)
                ? schema
                : new List<S57ObjectClassAttributeReference>();
            objectDefinitions.Add(new S57ObjectClassDefinition(item.Code, item.Acronym,
                references.AsReadOnly(), item.Label, item.Category, item.Definition, item.Agency,
                item.References));
        }
        var catalogue = new S57AttributeCatalogue(objectDefinitions, attributeDefinitions);
        return new S57ObjectCatalogueImportResult("3.1", catalogue, objects.Count, attributes.Count);
    }

    private static void ReadDefinitionRecord(S57DataRecord data, S57DataDescriptiveRecord ddr,
        IDictionary<int, ObjectDefinition> objects,
        IDictionary<(S57AttributeSet Set, int Code), AttributeDefinition> attributes)
    {
        if (data.FindFields("DDDF").Count != 1 || data.FindFields("DDDI").Count != 0 ||
            data.FindFields("DDSI").Count != 0 || data.Fields.Any(field => field.Tag is not ("0001" or "DDDF" or "DDDR")))
            throw new Iso8211Exception("OCDD ID records must contain one DDDF and optional DDDR fields only.");
        var values = Decode(data.FindFields("DDDF")[0], ddr);
        if (Text(values, 0, "DDDF RCNM") != "ID") throw new Iso8211Exception("OCDD DDDF RCNM must be ID.");
        var acronym = Text(values, 3, "DDDF OAAC").Trim();
        var code = Integer(values, 4, "DDDF OACO");
        var label = Text(values, 5, "DDDF OALL").Trim();
        var kind = Text(values, 6, "DDDF OATY");
        var definition = Text(values, 7, "DDDF DEFN").Trim();
        var agency = Text(values, 8, "DDDF AUTH").Trim();
        var references = data.FindFields("DDDR").Select(field => ReadReference(field, ddr)).ToArray();
        if (code is < 1 or > 65534 || string.IsNullOrWhiteSpace(acronym) || string.IsNullOrWhiteSpace(label))
            throw new Iso8211Exception("OCDD DDDF contains an invalid code, acronym or label.");
        if (Text(values, 2, "DDDF OORA") == "O")
        {
            var category = kind switch
            {
                "M" => S57ObjectClassCategory.Meta,
                "$" => S57ObjectClassCategory.Cartographic,
                "G" => S57ObjectClassCategory.Geo,
                "C" => S57ObjectClassCategory.Collection,
                _ => throw new Iso8211Exception($"OCDD object class {acronym} has invalid OATY '{kind}'.")
            };
            if (!objects.TryAdd(code, new ObjectDefinition(code, acronym, label, category, definition, agency, Array.AsReadOnly(references))))
                throw new Iso8211Exception($"Duplicate OCDD object-class code {code}.");
        }
        else if (Text(values, 2, "DDDF OORA") == "A")
        {
            var set = kind switch
            {
                "F" => S57AttributeSet.Feature,
                "N" => S57AttributeSet.National,
                "S" => S57AttributeSet.Spatial,
                _ => throw new Iso8211Exception($"OCDD attribute {acronym} has invalid OATY '{kind}'.")
            };
            if (!attributes.TryAdd((set, code), new AttributeDefinition(code, set, acronym, label, definition, agency, Array.AsReadOnly(references))))
                throw new Iso8211Exception($"Duplicate OCDD attribute definition {set}/{code}.");
        }
        else throw new Iso8211Exception("OCDD DDDF OORA must be O or A.");
    }

    private static void ReadDomainRecord(S57DataRecord data, S57DataDescriptiveRecord ddr,
        IDictionary<int, DomainDefinition> domains)
    {
        if (data.FindFields("DDDI").Count != 1 ||
            data.Fields.Any(field => field.Tag is not ("0001" or "DDDI" or "DDOM" or "DDRF")))
            throw new Iso8211Exception("OCDD IO records require one DDDI and one or more DDOM fields.");
        var values = Decode(data.FindFields("DDDI")[0], ddr);
        if (Text(values, 0, "DDDI RCNM") != "IO") throw new Iso8211Exception("OCDD DDDI RCNM must be IO.");
        var code = Integer(values, 2, "DDDI ATLB");
        var type = Text(values, 3, "DDDI ATDO");
        if (code is < 1 or > 65534 || type.Length != 1 || !"ELFIAS".Contains(type, StringComparison.Ordinal))
            throw new Iso8211Exception("OCDD DDDI contains an invalid ATLB or ATDO.");
        var domainValues = new List<(string Kind, string Value, string Description, string Definition, string Agency)>();
        foreach (var field in data.FindFields("DDOM"))
        {
            var domain = Decode(field, ddr);
            var rangeKind = Text(domain, 0, "DDOM RAVA");
            if (rangeKind is not ("M" or "N" or "V")) throw new Iso8211Exception($"OCDD DDOM for attribute {code} has invalid RAVA '{rangeKind}'.");
            domainValues.Add((rangeKind, Text(domain, 1, "DDOM DVAL"),
                Text(domain, 2, "DDOM DVSD"), Text(domain, 3, "DDOM DEFN"),
                Text(domain, 4, "DDOM AUTH")));
        }
        var references = data.FindFields("DDRF").Select(field => ReadReference(field, ddr)).ToArray();
        var definition = new DomainDefinition(code, type, Text(values, 4, "DDDI ADMU"),
            Text(values, 5, "DDDI ADFT"), Text(values, 6, "DDDI AUTH"), domainValues.AsReadOnly(),
            Array.AsReadOnly(references));
        if (!domains.TryAdd(code, definition)) throw new Iso8211Exception($"Duplicate OCDD DDDI attribute domain for code {code}.");
    }

    private static void ReadSchemaRecord(S57DataRecord data, S57DataDescriptiveRecord ddr,
        IDictionary<int, List<S57ObjectClassAttributeReference>> schemas)
    {
        if (data.FindFields("DDSI").Count != 1 || data.Fields.Any(field => field.Tag is not ("0001" or "DDSI" or "DDSC")))
            throw new Iso8211Exception("OCDD IS records require one DDSI and optional DDSC fields only.");
        var values = Decode(data.FindFields("DDSI")[0], ddr);
        if (Text(values, 0, "DDSI RCNM") != "IS") throw new Iso8211Exception("OCDD DDSI RCNM must be IS.");
        var objectCode = Integer(values, 2, "DDSI OBLB");
        if (objectCode is < 1 or > 65534) throw new Iso8211Exception("OCDD DDSI OBLB is outside the object-class code range.");
        var references = new List<S57ObjectClassAttributeReference>();
        foreach (var field in data.FindFields("DDSC"))
        {
            var schema = Decode(field, ddr);
            var attributeCode = Integer(schema, 0, "DDSC ATLB");
            var group = Text(schema, 1, "DDSC ASET");
            if (attributeCode is < 1 or > 65534 || group is not ("A" or "B" or "C"))
                throw new Iso8211Exception("OCDD DDSC contains an invalid ATLB or ASET.");
            references.Add(new S57ObjectClassAttributeReference(S57AttributeSet.Feature,
                attributeCode, AttributeGroup: group, AuthorizingAgency: Text(schema, 2, "DDSC AUTH")));
        }
        if (!schemas.TryAdd(objectCode, references)) throw new Iso8211Exception($"Duplicate OCDD schema record for object class {objectCode}.");
    }

    private static S57CatalogueReference ReadReference(Iso8211Field field, S57DataDescriptiveRecord ddr)
    {
        var values = Decode(field, ddr);
        var type = Text(values, 0, field.Tag + " RFTP").Trim();
        var value = Text(values, 1, field.Tag + " RFVL").Trim();
        if (type.Length != 2 || string.IsNullOrWhiteSpace(value))
            throw new Iso8211Exception($"OCDD {field.Tag} contains an invalid reference type or value.");
        return new S57CatalogueReference(type, value);
    }

    private static (string Name, long Id) ReadRecordIdentity(Iso8211Field field)
    {
        if (field.Tag != "0001" || field.Data.Length != 12)
            throw new Iso8211Exception("OCDD ASCII 0001 record identity must contain a two-character RCNM and ten-digit RCID.");
        var name = Encoding.ASCII.GetString(field.Data, 0, 2);
        if (name is not ("ID" or "IO" or "IS") ||
            !long.TryParse(Encoding.ASCII.GetString(field.Data, 2, 10), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id is < 1 or > 4_294_967_294)
            throw new Iso8211Exception("OCDD 0001 contains an invalid RCNM or RCID.");
        return (name, id);
    }

    private static IReadOnlyList<S57DecodedValue> Decode(Iso8211Field field, S57DataDescriptiveRecord ddr)
    {
        var definition = ddr.FindField(field.Tag) ?? throw new Iso8211Exception($"OCDD DDR does not define field {field.Tag}.");
        return S57FormatControlDecoder.Decode(field, definition);
    }

    private static string Text(IReadOnlyList<S57DecodedValue> values, int index, string name)
    {
        if (index >= values.Count || values[index].Kind != S57DecodedValueKind.Text)
            throw new Iso8211Exception($"OCDD {name} is missing or is not ASCII text.");
        return (string)values[index].Value;
    }

    private static int Integer(IReadOnlyList<S57DecodedValue> values, int index, string name)
    {
        if (index >= values.Count || values[index].Kind != S57DecodedValueKind.Integer)
            throw new Iso8211Exception($"OCDD {name} is missing or is not an integer.");
        try { return Convert.ToInt32(values[index].Value, CultureInfo.InvariantCulture); }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        { throw new Iso8211Exception($"OCDD {name} is outside the supported integer range."); }
    }
}