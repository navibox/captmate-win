using System.Buffers.Binary;

namespace CaptMate.Core.Enc;

public sealed record S57DataSetParameters(
    long RecordId,
    int HorizontalDatumCode,
    int VerticalDatumCode,
    int SoundingDatumCode,
    long CompilationScale,
    int DepthUnitCode,
    int HeightUnitCode,
    int PositionalAccuracyUnitCode,
    S57CoordinateUnits CoordinateUnits,
    int CoordinateMultiplier,
    int SoundingMultiplier)
{
    public S57CoordinateMultipliers CoordinateMultipliers =>
        new(CoordinateMultiplier, SoundingMultiplier, CoordinateUnits);
}

/// <summary>
/// Reads binary and ASCII S-57 DSPM dataset-parameter fields. Datum and unit
/// catalogue codes are retained numerically; no physical-unit assumptions are made.
/// </summary>
public static class S57DataSetParametersReader
{
    private const int BinaryFieldLength = 24;

    public static S57DataSetParameters ReadAscii(
        Iso8211Field field, S57FieldDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(definition);
        if (field.Tag != "DSPM" || definition.Tag != "DSPM")
            throw new ArgumentException("Expected a DSPM field and matching DDR definition.", nameof(field));

        var values = S57FormatControlDecoder.Decode(field, definition);
        if (values.Count is < 12 or > 13)
            throw new Iso8211Exception("ASCII S-57 DSPM must contain 12 required subfields and an optional comment.");
        string TextAt(int index) => values[index].Kind == S57DecodedValueKind.Text
            ? (string)values[index].Value
            : throw new Iso8211Exception($"ASCII S-57 DSPM subfield {index} must be text.");
        long IntegerAt(int index) => values[index].Kind == S57DecodedValueKind.Integer
            ? (long)values[index].Value
            : throw new Iso8211Exception($"ASCII S-57 DSPM subfield {index} must be an integer.");

        if (TextAt(0) != "DP")
            throw new Iso8211Exception("ASCII S-57 DSPM RCNM must be 'DP'.");
        var recordId = IntegerAt(1);
        var horizontalDatum = IntegerAt(2);
        var verticalDatum = IntegerAt(3);
        var soundingDatum = IntegerAt(4);
        var compilationScale = IntegerAt(5);
        var depthUnit = IntegerAt(6);
        var heightUnit = IntegerAt(7);
        var accuracyUnit = IntegerAt(8);
        var coordinateUnits = TextAt(9) switch
        {
            "LL" => S57CoordinateUnits.Geographic,
            "EN" => S57CoordinateUnits.Projected,
            "UC" => S57CoordinateUnits.ChartUnits,
            var value => throw new Iso8211Exception($"Unsupported ASCII S-57 DSPM COUN value '{value}'.")
        };
        var coordinateMultiplier = IntegerAt(10);
        var soundingMultiplier = IntegerAt(11);

        if (recordId is <= 0 or >= uint.MaxValue)
            throw new Iso8211Exception("ASCII S-57 DSPM RCID is outside the valid record-ID range.");
        if (compilationScale <= 0)
            throw new Iso8211Exception("ASCII S-57 DSPM CSCL must be positive.");
        if (horizontalDatum is < 0 or > byte.MaxValue ||
            verticalDatum is < 0 or > byte.MaxValue ||
            soundingDatum is < 0 or > byte.MaxValue ||
            depthUnit is < 0 or > byte.MaxValue ||
            heightUnit is < 0 or > byte.MaxValue ||
            accuracyUnit is < 0 or > byte.MaxValue)
            throw new Iso8211Exception("ASCII S-57 DSPM datum and unit codes must fit their defined one-byte ranges.");
        if (coordinateMultiplier is <= 0 or > int.MaxValue ||
            soundingMultiplier is <= 0 or > int.MaxValue)
            throw new Iso8211Exception("ASCII S-57 DSPM COMF and SOMF must be positive supported integer multipliers.");

        return new S57DataSetParameters(recordId,
            (int)horizontalDatum, (int)verticalDatum, (int)soundingDatum,
            compilationScale, (int)depthUnit, (int)heightUnit, (int)accuracyUnit,
            coordinateUnits, (int)coordinateMultiplier, (int)soundingMultiplier);
    }

    public static S57DataSetParameters Read(Iso8211Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "DSPM")
            throw new ArgumentException("Expected a DSPM field.", nameof(field));
        var data = field.Data;
        if (data.Length != BinaryFieldLength)
            throw new Iso8211Exception("Binary S-57 DSPM must contain exactly 24 bytes.");
        if (data[0] != 20)
            throw new Iso8211Exception("S-57 DSPM RCNM must identify the DP dataset-parameter record.");

        var recordId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
        var compilationScale = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
        var coordinateMultiplier = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16, 4));
        var soundingMultiplier = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20, 4));
        if (recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("S-57 DSPM RCID is outside the valid record-ID range.");
        if (compilationScale == 0)
            throw new Iso8211Exception("S-57 DSPM CSCL must be positive.");
        if (coordinateMultiplier is 0 or > int.MaxValue || soundingMultiplier is 0 or > int.MaxValue)
            throw new Iso8211Exception("S-57 DSPM COMF and SOMF must be positive supported integer multipliers.");

        var units = data[15] switch
        {
            1 => S57CoordinateUnits.Geographic,
            2 => S57CoordinateUnits.Projected,
            3 => S57CoordinateUnits.ChartUnits,
            _ => throw new Iso8211Exception($"Unsupported S-57 DSPM COUN code {data[15]}.")
        };

        return new S57DataSetParameters(
            recordId,
            data[5],
            data[6],
            data[7],
            compilationScale,
            data[12],
            data[13],
            data[14],
            units,
            (int)coordinateMultiplier,
            (int)soundingMultiplier);
    }
}
