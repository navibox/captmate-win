using System.Buffers.Binary;

namespace CaptMate.Core.Enc;

public enum S57ArcCurveType
{
    ArcThreePointCentre = 1,
    EllipticalArc = 2,
    UniformBSpline = 3,
    PiecewiseBezier = 4,
    NonUniformRationalBSpline = 5
}

public enum S57ConstructionSurface
{
    Ellipsoidal = 1,
    Planar = 2
}

public sealed record S57Arc(
    S57Coordinate2D Start,
    S57Coordinate2D Centre,
    S57Coordinate2D End);

public sealed record S57EllipticalArc(
    S57Coordinate2D Start,
    S57Coordinate2D Centre,
    S57Coordinate2D End,
    S57Coordinate2D MajorAxisPoint,
    S57Coordinate2D MinorAxisPoint);

public sealed record S57ArcCurveDefinition(
    S57ArcCurveType Type,
    S57ConstructionSurface Surface,
    int Order,
    decimal Resolution,
    uint FloatingPointMultiplier,
    IReadOnlyList<S57Arc> Arcs,
    IReadOnlyList<S57EllipticalArc> EllipticalArcs,
    IReadOnlyList<S57Coordinate2D> ControlPoints);

/// <summary>
/// Reads binary S-57 ARCC definitions and their associated AR2D, EL2D or
/// CT2D coordinate arrays. It preserves polynomial control points but does
/// not claim to regenerate vendor-specific spline implementations.
/// </summary>
public static class S57ArcCurveReader
{
    private const int ArcFieldLength = 24;
    private const int EllipseFieldLength = 40;
    private const int CoordinatePairLength = 8;

    public static IReadOnlyList<S57ArcCurveDefinition> ReadBinary(S57DataRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var hasCurveCoordinates = record.Fields.Any(field =>
            field.Tag is "AR2D" or "EL2D" or "CT2D");
        var definitions = record.FindFields("ARCC");
        if (definitions.Count == 0)
        {
            if (hasCurveCoordinates)
                throw new Iso8211Exception("S-57 AR2D/EL2D/CT2D fields require a preceding ARCC definition.");
            return Array.Empty<S57ArcCurveDefinition>();
        }
        if (record.FindFields("SG2D").Count != 0 || record.FindFields("SG3D").Count != 0)
            throw new Iso8211Exception("S-57 ARCC curves are mutually exclusive with SG2D and SG3D coordinate fields.");

        var result = new List<S57ArcCurveDefinition>();
        var currentIndex = -1;
        var currentFields = new List<Iso8211Field>();
        foreach (var field in record.Fields)
        {
            if (field.Tag == "ARCC")
            {
                if (currentIndex >= 0)
                    result.Add(ParseDefinition(definitions[currentIndex], currentFields));
                currentIndex++;
                currentFields = [];
                continue;
            }

            if (field.Tag is "AR2D" or "EL2D" or "CT2D")
            {
                if (currentIndex < 0)
                    throw new Iso8211Exception($"S-57 {field.Tag} field occurs before its ARCC definition.");
                currentFields.Add(field);
            }
            else if (currentIndex >= 0 && field.Tag is not ("VRID" or "VRPT" or "ATTV" or "VRPC" or "SGCC"))
            {
                throw new Iso8211Exception($"Unexpected S-57 field '{field.Tag}' inside an ARCC coordinate sequence.");
            }
        }

        if (currentIndex >= 0)
            result.Add(ParseDefinition(definitions[currentIndex], currentFields));
        return result;
    }

    private static S57ArcCurveDefinition ParseDefinition(
        Iso8211Field definition, IReadOnlyList<Iso8211Field> coordinateFields)
    {
        var data = definition.Data;
        if (data.Length != 11)
            throw new Iso8211Exception("Binary S-57 ARCC must contain 11 bytes (ATYP, SURF, ORDR, RESO and FPMF).");

        var type = data[0] switch
        {
            1 => S57ArcCurveType.ArcThreePointCentre,
            2 => S57ArcCurveType.EllipticalArc,
            3 => S57ArcCurveType.UniformBSpline,
            4 => S57ArcCurveType.PiecewiseBezier,
            5 => S57ArcCurveType.NonUniformRationalBSpline,
            _ => throw new Iso8211Exception($"Unsupported S-57 ARCC ATYP code {data[0]}.")
        };
        var surface = data[1] switch
        {
            1 => S57ConstructionSurface.Ellipsoidal,
            2 => S57ConstructionSurface.Planar,
            _ => throw new Iso8211Exception($"Unsupported S-57 ARCC SURF code {data[1]}.")
        };
        var order = data[2];
        if (order is < 1 or > 9)
            throw new Iso8211Exception("S-57 ARCC ORDR must be in the range 1..9.");
        var rawResolution = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(3, 4));
        var multiplier = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(7, 4));
        if (rawResolution == 0 || multiplier == 0)
            throw new Iso8211Exception("S-57 ARCC RESO and FPMF must be positive.");
        var resolution = (decimal)rawResolution / multiplier;

        var arcs = new List<S57Arc>();
        var ellipses = new List<S57EllipticalArc>();
        var controlPoints = new List<S57Coordinate2D>();
        var expectedTag = type switch
        {
            S57ArcCurveType.ArcThreePointCentre => "AR2D",
            S57ArcCurveType.EllipticalArc => "EL2D",
            _ => "CT2D"
        };
        foreach (var field in coordinateFields)
        {
            if (field.Tag != expectedTag)
                throw new Iso8211Exception($"S-57 ARCC type {type} requires {expectedTag}, not {field.Tag}.");
            switch (type)
            {
                case S57ArcCurveType.ArcThreePointCentre:
                    ReadArcs(field.Data, arcs);
                    break;
                case S57ArcCurveType.EllipticalArc:
                    ReadEllipses(field.Data, ellipses);
                    break;
                default:
                    ReadControlPoints(field.Data, controlPoints);
                    break;
            }
        }

        if (arcs.Count == 0 && ellipses.Count == 0 && controlPoints.Count == 0)
            throw new Iso8211Exception($"S-57 ARCC type {type} has no associated coordinate data.");
        if ((type is S57ArcCurveType.UniformBSpline or S57ArcCurveType.PiecewiseBezier or
            S57ArcCurveType.NonUniformRationalBSpline) && controlPoints.Count < 2)
            throw new Iso8211Exception("S-57 polynomial curve definitions require at least two CT2D control points.");

        return new S57ArcCurveDefinition(type, surface, order, resolution, multiplier,
            arcs, ellipses, controlPoints);
    }

    private static void ReadArcs(byte[] data, List<S57Arc> result)
    {
        if (data.Length == 0 || data.Length % ArcFieldLength != 0)
            throw new Iso8211Exception("Binary S-57 AR2D must contain complete three-point arc coordinate groups.");
        for (var offset = 0; offset < data.Length; offset += ArcFieldLength)
            result.Add(new S57Arc(ReadCoordinate(data, offset),
                ReadCoordinate(data, offset + CoordinatePairLength),
                ReadCoordinate(data, offset + CoordinatePairLength * 2)));
    }

    private static void ReadEllipses(byte[] data, List<S57EllipticalArc> result)
    {
        if (data.Length == 0 || data.Length % EllipseFieldLength != 0)
            throw new Iso8211Exception("Binary S-57 EL2D must contain complete five-point elliptical arc groups.");
        for (var offset = 0; offset < data.Length; offset += EllipseFieldLength)
            result.Add(new S57EllipticalArc(
                ReadCoordinate(data, offset),
                ReadCoordinate(data, offset + CoordinatePairLength),
                ReadCoordinate(data, offset + CoordinatePairLength * 2),
                ReadCoordinate(data, offset + CoordinatePairLength * 3),
                ReadCoordinate(data, offset + CoordinatePairLength * 4)));
    }

    private static void ReadControlPoints(byte[] data, List<S57Coordinate2D> result)
    {
        if (data.Length == 0 || data.Length % CoordinatePairLength != 0)
            throw new Iso8211Exception("Binary S-57 CT2D must contain complete Y/X coordinate pairs.");
        for (var offset = 0; offset < data.Length; offset += CoordinatePairLength)
            result.Add(ReadCoordinate(data, offset));
    }

    private static S57Coordinate2D ReadCoordinate(byte[] data, int offset) =>
        new(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 4, 4)));
}
