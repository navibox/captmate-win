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
/// Reads the binary S-57 DSPM dataset-parameter field. ASCII DSPM and
/// interpretation of datum/unit catalogue codes remain separate work.
/// </summary>
public static class S57DataSetParametersReader
{
    private const int BinaryFieldLength = 24;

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
