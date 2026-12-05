using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using CaptMate.Core.Geo;

namespace CaptMate.Core.Enc;

public enum S57TopologyIndicator
{
    BeginningNode = 1,
    EndNode = 2,
    LeftFace = 3,
    RightFace = 4,
    ContainingFace = 5,
    Null = 255
}

public enum S57CoordinateUnits
{
    Geographic,
    Projected,
    ChartUnits
}

public sealed record S57VectorRecordIdentifier(
    int RecordNameCode,
    long RecordId,
    int RecordVersion,
    S57RecordUpdateInstruction UpdateInstruction)
{
    public string RecordName => RecordNameCode switch
    {
        110 => "VI",
        120 => "VC",
        130 => "VE",
        140 => "VF",
        _ => throw new Iso8211Exception($"Unsupported S-57 vector record name code {RecordNameCode}.")
    };
}

public sealed record S57VectorPointer(
    S57SpatialRecordReference Target,
    S57PointerOrientation Orientation,
    S57PointerUsage Usage,
    S57TopologyIndicator Topology,
    S57PointerMasking Masking);

public sealed record S57Coordinate2D(int Y, int X)
{
    public GeoPosition ToGeographicPosition(S57CoordinateMultipliers multipliers)
    {
        ArgumentNullException.ThrowIfNull(multipliers);
        if (multipliers.Units != S57CoordinateUnits.Geographic)
            throw new InvalidOperationException("Coordinates cannot be converted to latitude/longitude unless DSPM coordinate units are geographic.");
        return new GeoPosition(
            Y / (double)multipliers.CoordinateMultiplier,
            X / (double)multipliers.CoordinateMultiplier);
    }
}

public sealed record S57Coordinate3D(int Y, int X, int ThirdCoordinate)
{
    public S57ScaledCoordinate3D Scale(S57CoordinateMultipliers multipliers)
    {
        ArgumentNullException.ThrowIfNull(multipliers);
        return new S57ScaledCoordinate3D(
            Y / (double)multipliers.CoordinateMultiplier,
            X / (double)multipliers.CoordinateMultiplier,
            ThirdCoordinate / (decimal)multipliers.SoundingMultiplier);
    }
}

public sealed record S57RealCoordinate2D(decimal Y, decimal X)
{
    public GeoPosition ToGeographicPosition(S57CoordinateUnits units)
    {
        if (units != S57CoordinateUnits.Geographic)
            throw new InvalidOperationException("Real coordinates cannot be converted to latitude/longitude unless DSPM coordinate units are geographic.");
        return new GeoPosition((double)Y, (double)X);
    }
}

public sealed record S57RealCoordinate3D(decimal Y, decimal X, decimal ThirdCoordinate)
{
    public S57ScaledCoordinate3D ToScaledCoordinate(S57CoordinateUnits units)
    {
        if (units != S57CoordinateUnits.Geographic)
            throw new InvalidOperationException("Real coordinates cannot be converted to latitude/longitude unless DSPM coordinate units are geographic.");
        return new S57ScaledCoordinate3D((double)Y, (double)X, ThirdCoordinate);
    }
}

public sealed record S57ScaledCoordinate3D(double Y, double X, decimal ThirdCoordinate);

public sealed record S57CoordinateMultipliers
{
    public S57CoordinateMultipliers(
        int coordinateMultiplier, int soundingMultiplier, S57CoordinateUnits units)
    {
        if (coordinateMultiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(coordinateMultiplier));
        if (soundingMultiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(soundingMultiplier));
        if (!Enum.IsDefined(units))
            throw new ArgumentOutOfRangeException(nameof(units));
        CoordinateMultiplier = coordinateMultiplier;
        SoundingMultiplier = soundingMultiplier;
        Units = units;
    }

    public int CoordinateMultiplier { get; }
    public int SoundingMultiplier { get; }
    public S57CoordinateUnits Units { get; }
}

/// <summary>
/// Partial S-57 vector record model. Binary coordinates remain encoded
/// integers until DSPM multipliers are supplied; ASCII real coordinates are
/// retained as decimals. No CRS or physical depth unit is inferred.
/// </summary>
public sealed record S57VectorRecord(
    S57VectorRecordIdentifier Identifier,
    IReadOnlyList<S57VectorPointer> Pointers,
    IReadOnlyList<S57Coordinate2D> Coordinates2D,
    IReadOnlyList<S57Coordinate3D> Coordinates3D)
{
    public IReadOnlyList<S57RealCoordinate2D> RealCoordinates2D { get; init; } = Array.Empty<S57RealCoordinate2D>();
    public IReadOnlyList<S57RealCoordinate3D> RealCoordinates3D { get; init; } = Array.Empty<S57RealCoordinate3D>();
    public IReadOnlyList<S57ArcCurveDefinition> ArcCurves { get; init; } = Array.Empty<S57ArcCurveDefinition>();
    public IReadOnlyList<S57VectorAttribute> Attributes { get; init; } = Array.Empty<S57VectorAttribute>();
}

/// <summary>
/// Decodes VRID and VRPT in binary or ASCII forms, binary and variable-width
/// ASCII SG2D/SG3D coordinates, and binary ARCC curve definitions with their
/// AR2D/EL2D/CT2D coordinate data. Curve interpolation and update application
/// remain separate stages.
/// </summary>
public static class S57VectorRecordReader
{
    public static S57VectorRecord Read(
        S57DataRecord record, S57PointerEncoding encoding = S57PointerEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));
        var supportedTags = new HashSet<string>(StringComparer.Ordinal)
            { "0001", "VRID", "ATTV", "VRPT", "SG2D", "SG3D", "ARCC", "AR2D", "EL2D", "CT2D" };
        foreach (var field in record.Fields)
            if (!supportedTags.Contains(field.Tag))
                throw new NotSupportedException($"S-57 vector field '{field.Tag}' is not supported by the current vector-record model.");
        var hasCurves = record.Fields.Any(field =>
            field.Tag is "ARCC" or "AR2D" or "EL2D" or "CT2D");
        if (hasCurves && encoding != S57PointerEncoding.Binary)
            throw new NotSupportedException("ASCII S-57 ARCC/AR2D/EL2D/CT2D decoding is not yet supported.");

        var identifiers = record.FindFields("VRID");
        if (identifiers.Count != 1)
            throw new Iso8211Exception("An S-57 vector record must contain exactly one VRID field.");
        var identifier = ReadIdentifier(identifiers[0].Data, encoding);
        var pointers = record.FindFields("VRPT")
            .Select(field => ReadPointer(field.Data, encoding)).ToArray();
        var coordinate2DFields = record.FindFields("SG2D");
        var coordinate3DFields = record.FindFields("SG3D");
        if (coordinate2DFields.Count != 0 && coordinate3DFields.Count != 0)
            throw new Iso8211Exception("An S-57 vector record must not mix SG2D and SG3D coordinate representations.");

        var coordinates2D = coordinate2DFields
            .SelectMany(field => ReadCoordinates2D(field.Data, encoding)).ToArray();
        var coordinates3D = coordinate3DFields
            .SelectMany(field => ReadCoordinates3D(field.Data, encoding)).ToArray();
        var curves = encoding == S57PointerEncoding.Binary
            ? S57ArcCurveReader.ReadBinary(record)
            : Array.Empty<S57ArcCurveDefinition>();
        if (curves.Count != 0 && identifier.RecordNameCode != 130)
            throw new Iso8211Exception("S-57 ARCC curve definitions are valid only on edge (VE) spatial records.");
        var attributeEncoding = encoding == S57PointerEncoding.Binary
            ? S57AttributeEncoding.Binary : S57AttributeEncoding.Ascii;
        var attributes = record.FindFields("ATTV")
            .Select(field => S57VectorAttributeReader.Read(field, attributeEncoding)).ToArray();
        if (attributes.Select(item => item.Code).Distinct().Count() != attributes.Length)
            throw new Iso8211Exception("S-57 vector record contains duplicate ATTV attribute codes.");
        return new S57VectorRecord(identifier, pointers, coordinates2D, coordinates3D)
        {
            ArcCurves = curves,
            Attributes = attributes
        };
    }

    public static S57VectorRecord Read(S57DataRecord record, S57DataDescriptiveRecord ddr)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ddr);
        if (record.Fields.Any(field => field.Tag is "ARCC" or "AR2D" or "EL2D" or "CT2D"))
            throw new NotSupportedException("ASCII S-57 ARCC/AR2D/EL2D/CT2D decoding is not yet supported.");

        var coordinate2DFields = record.FindFields("SG2D");
        var coordinate3DFields = record.FindFields("SG3D");
        if (coordinate2DFields.Count != 0 && coordinate3DFields.Count != 0)
            throw new Iso8211Exception("An S-57 vector record must not mix SG2D and SG3D coordinate representations.");

        var coordinateFreeRecord = new S57DataRecord(
            record.Fields.Where(field => field.Tag is not ("SG2D" or "SG3D")).ToArray());
        var vector = Read(coordinateFreeRecord, S57PointerEncoding.Ascii);

        IReadOnlyList<S57RealCoordinate2D> coordinates2D = Array.Empty<S57RealCoordinate2D>();
        IReadOnlyList<S57RealCoordinate3D> coordinates3D = Array.Empty<S57RealCoordinate3D>();
        if (coordinate2DFields.Count != 0)
        {
            var definition = ddr.FindField("SG2D") ??
                throw new Iso8211Exception("ASCII SG2D has no DDR field definition.");
            coordinates2D = coordinate2DFields.SelectMany(field =>
                ReadAsciiCoordinates2D(field, definition)).ToArray();
        }
        if (coordinate3DFields.Count != 0)
        {
            var definition = ddr.FindField("SG3D") ??
                throw new Iso8211Exception("ASCII SG3D has no DDR field definition.");
            coordinates3D = coordinate3DFields.SelectMany(field =>
                ReadAsciiCoordinates3D(field, definition)).ToArray();
        }

        var attributes = record.FindFields("ATTV")
            .Select(field => S57VectorAttributeReader.Read(field, S57AttributeEncoding.Ascii)).ToArray();
        if (attributes.Select(item => item.Code).Distinct().Count() != attributes.Length)
            throw new Iso8211Exception("S-57 vector record contains duplicate ATTV attribute codes.");
        return vector with
        {
            RealCoordinates2D = coordinates2D,
            RealCoordinates3D = coordinates3D,
            Attributes = attributes
        };
    }

    private static IReadOnlyList<S57RealCoordinate2D> ReadAsciiCoordinates2D(
        Iso8211Field field, S57FieldDefinition definition)
    {
        var values = S57FormatControlDecoder.Decode(field, definition);
        if (values.Count == 0 || values.Count % 2 != 0)
            throw new Iso8211Exception("ASCII SG2D must contain a non-zero number of complete Y/X coordinate pairs.");
        var coordinates = new List<S57RealCoordinate2D>(values.Count / 2);
        for (var i = 0; i < values.Count; i += 2)
            coordinates.Add(new S57RealCoordinate2D(
                RequireReal(values[i], field.Tag), RequireReal(values[i + 1], field.Tag)));
        return coordinates;
    }

    private static IReadOnlyList<S57RealCoordinate3D> ReadAsciiCoordinates3D(
        Iso8211Field field, S57FieldDefinition definition)
    {
        var values = S57FormatControlDecoder.Decode(field, definition);
        if (values.Count == 0 || values.Count % 3 != 0)
            throw new Iso8211Exception("ASCII SG3D must contain a non-zero number of complete Y/X/third-coordinate tuples.");
        var coordinates = new List<S57RealCoordinate3D>(values.Count / 3);
        for (var i = 0; i < values.Count; i += 3)
            coordinates.Add(new S57RealCoordinate3D(
                RequireReal(values[i], field.Tag),
                RequireReal(values[i + 1], field.Tag),
                RequireReal(values[i + 2], field.Tag)));
        return coordinates;
    }

    private static decimal RequireReal(S57DecodedValue value, string tag) =>
        value.Kind == S57DecodedValueKind.Real
            ? (decimal)value.Value
            : throw new Iso8211Exception($"ASCII S-57 {tag} coordinate components must use real format controls.");

    private static S57VectorRecordIdentifier ReadIdentifier(byte[] data, S57PointerEncoding encoding)
    {
        if (encoding == S57PointerEncoding.Binary)
        {
            if (data.Length != 8)
                throw new Iso8211Exception("Binary S-57 VRID must contain 8 bytes.");
            var name = data[0];
            var id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
            var version = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(5, 2));
            var update = ReadUpdate(data[7]);
            ValidateIdentity(name, id, version);
            return new S57VectorRecordIdentifier(name, id, version, update);
        }

        if (data.Length != 16)
            throw new Iso8211Exception("ASCII S-57 VRID must contain 16 characters.");
        var recordName = Encoding.ASCII.GetString(data, 0, 2);
        var nameCode = recordName switch
        {
            "VI" => 110, "VC" => 120, "VE" => 130, "VF" => 140,
            _ => throw new Iso8211Exception($"Unsupported ASCII S-57 VRID record name '{recordName}'.")
        };
        if (!uint.TryParse(Encoding.ASCII.GetString(data, 2, 10), NumberStyles.None,
                CultureInfo.InvariantCulture, out var recordId) ||
            !ushort.TryParse(Encoding.ASCII.GetString(data, 12, 3), NumberStyles.None,
                CultureInfo.InvariantCulture, out var recordVersion))
            throw new Iso8211Exception("ASCII S-57 VRID contains an invalid record ID or version.");
        var asciiUpdate = ReadUpdate(data[15]);
        ValidateIdentity(nameCode, recordId, recordVersion);
        return new S57VectorRecordIdentifier(nameCode, recordId, recordVersion, asciiUpdate);
    }

    private static S57VectorPointer ReadPointer(byte[] data, S57PointerEncoding encoding)
    {
        int nameCode;
        uint recordId;
        byte orientation;
        byte usage;
        byte topology;
        byte masking;
        if (encoding == S57PointerEncoding.Binary)
        {
            if (data.Length != 9)
                throw new Iso8211Exception("Binary S-57 VRPT must contain 9 bytes.");
            nameCode = data[0];
            recordId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
            orientation = data[5];
            usage = data[6];
            topology = data[7];
            masking = data[8];
        }
        else
        {
            if (data.Length != 16)
                throw new Iso8211Exception("ASCII S-57 VRPT must contain 16 characters.");
            var name = Encoding.ASCII.GetString(data, 0, 12);
            nameCode = name[..2] switch
            {
                "VI" => 110, "VC" => 120, "VE" => 130, "VF" => 140,
                _ => throw new Iso8211Exception($"Unsupported ASCII S-57 VRPT record name '{name[..2]}'.")
            };
            if (!uint.TryParse(name.AsSpan(2, 10), NumberStyles.None,
                    CultureInfo.InvariantCulture, out recordId))
                throw new Iso8211Exception("ASCII S-57 VRPT contains an invalid record ID.");
            orientation = data[12];
            usage = data[13];
            topology = data[14];
            masking = data[15];
        }

        if (recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("S-57 VRPT contains an invalid target record ID.");
        return new S57VectorPointer(
            new S57SpatialRecordReference(nameCode, recordId),
            ReadOrientation(orientation), ReadUsage(usage),
            ReadTopology(topology), ReadMasking(masking));
    }

    private static IReadOnlyList<S57Coordinate2D> ReadCoordinates2D(byte[] data, S57PointerEncoding encoding)
    {
        if (encoding != S57PointerEncoding.Binary)
            throw new Iso8211Exception("ASCII SG2D variable-width real decoding is not yet supported.");
        if (data.Length == 0 || data.Length % 8 != 0)
            throw new Iso8211Exception("Binary SG2D data length must be a non-zero multiple of 8 bytes.");
        var result = new List<S57Coordinate2D>(data.Length / 8);
        for (var offset = 0; offset < data.Length; offset += 8)
            result.Add(new S57Coordinate2D(
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 4, 4))));
        return result;
    }

    private static IReadOnlyList<S57Coordinate3D> ReadCoordinates3D(byte[] data, S57PointerEncoding encoding)
    {
        if (encoding != S57PointerEncoding.Binary)
            throw new Iso8211Exception("ASCII SG3D variable-width real decoding is not yet supported.");
        if (data.Length == 0 || data.Length % 12 != 0)
            throw new Iso8211Exception("Binary SG3D data length must be a non-zero multiple of 12 bytes.");
        var result = new List<S57Coordinate3D>(data.Length / 12);
        for (var offset = 0; offset < data.Length; offset += 12)
            result.Add(new S57Coordinate3D(
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 8, 4))));
        return result;
    }

    private static void ValidateIdentity(int name, uint id, ushort version)
    {
        if (name is not (110 or 120 or 130 or 140) || id is 0 or uint.MaxValue)
            throw new Iso8211Exception("S-57 VRID contains an invalid vector record name or ID.");
        if (version is < 1 or > 999)
            throw new Iso8211Exception("S-57 VRID record version must be within 1..999.");
    }

    private static S57RecordUpdateInstruction ReadUpdate(byte value) => value switch
    {
        1 or (byte)'I' => S57RecordUpdateInstruction.Insert,
        2 or (byte)'D' => S57RecordUpdateInstruction.Delete,
        3 or (byte)'M' => S57RecordUpdateInstruction.Modify,
        _ => throw new Iso8211Exception($"Invalid S-57 vector update instruction {value}.")
    };

    private static S57PointerOrientation ReadOrientation(byte value) => value switch
    {
        1 or (byte)'F' => S57PointerOrientation.Forward,
        2 or (byte)'R' => S57PointerOrientation.Reverse,
        255 or (byte)'N' => S57PointerOrientation.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 VRPT orientation value {value}.")
    };

    private static S57PointerUsage ReadUsage(byte value) => value switch
    {
        1 or (byte)'E' => S57PointerUsage.Exterior,
        2 or (byte)'I' => S57PointerUsage.Interior,
        3 or (byte)'C' => S57PointerUsage.ExteriorTruncated,
        255 or (byte)'N' => S57PointerUsage.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 VRPT usage value {value}.")
    };

    private static S57TopologyIndicator ReadTopology(byte value) => value switch
    {
        1 or (byte)'B' => S57TopologyIndicator.BeginningNode,
        2 or (byte)'E' => S57TopologyIndicator.EndNode,
        3 or (byte)'S' => S57TopologyIndicator.LeftFace,
        4 or (byte)'D' => S57TopologyIndicator.RightFace,
        5 or (byte)'F' => S57TopologyIndicator.ContainingFace,
        255 or (byte)'N' => S57TopologyIndicator.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 VRPT topology value {value}.")
    };

    private static S57PointerMasking ReadMasking(byte value) => value switch
    {
        1 or (byte)'M' => S57PointerMasking.Mask,
        2 or (byte)'S' => S57PointerMasking.Show,
        255 or (byte)'N' => S57PointerMasking.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 VRPT masking value {value}.")
    };
}
