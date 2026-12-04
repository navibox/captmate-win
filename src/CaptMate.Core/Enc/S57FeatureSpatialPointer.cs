using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public enum S57PointerEncoding
{
    Binary,
    Ascii
}

public enum S57PointerOrientation
{
    Forward = 1,
    Reverse = 2,
    Null = 255
}

public enum S57PointerUsage
{
    Exterior = 1,
    Interior = 2,
    ExteriorTruncated = 3,
    Null = 255
}

public enum S57PointerMasking
{
    Mask = 1,
    Show = 2,
    Null = 255
}

public sealed record S57SpatialRecordReference(int RecordNameCode, long RecordId)
{
    public string RecordName => RecordNameCode switch
    {
        110 => "VI",
        120 => "VC",
        130 => "VE",
        140 => "VF",
        _ => throw new Iso8211Exception($"Unsupported S-57 spatial record name code {RecordNameCode}.")
    };
}

public sealed record S57FeatureSpatialPointer(
    S57SpatialRecordReference Target,
    S57PointerOrientation Orientation,
    S57PointerUsage Usage,
    S57PointerMasking Masking);

/// <summary>
/// Decodes one FSPT pointer in either S-57 binary or ASCII representation.
/// Binary NAME is a 40-bit value (one RCNM byte followed by a 32-bit RCID).
/// </summary>
public static class S57FeatureSpatialPointerReader
{
    public static S57FeatureSpatialPointer Read(
        Iso8211Field field, S57PointerEncoding encoding = S57PointerEncoding.Binary)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "FSPT")
            throw new ArgumentException("Expected an FSPT field.", nameof(field));
        if (!Enum.IsDefined(encoding))
            throw new ArgumentOutOfRangeException(nameof(encoding));

        return encoding switch
        {
            S57PointerEncoding.Binary => ReadBinary(field.Data),
            S57PointerEncoding.Ascii => ReadAscii(field.Data),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };
    }

    private static S57FeatureSpatialPointer ReadBinary(byte[] data)
    {
        if (data.Length != 8)
            throw new Iso8211Exception("Binary S-57 FSPT must contain an 8-byte pointer.");
        var recordName = data[0];
        var recordId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
        if (recordName is not (110 or 120 or 130 or 140) || recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("Binary S-57 FSPT contains an invalid spatial record name or ID.");
        return new S57FeatureSpatialPointer(
            new S57SpatialRecordReference(recordName, recordId),
            ReadOrientation(data[5]),
            ReadUsage(data[6]),
            ReadMasking(data[7]));
    }

    private static S57FeatureSpatialPointer ReadAscii(byte[] data)
    {
        if (data.Length != 15)
            throw new Iso8211Exception("ASCII S-57 FSPT must contain a 12-character NAME and three one-character indicators.");
        var name = Encoding.ASCII.GetString(data, 0, 12);
        var code = name[..2] switch
        {
            "VI" => 110,
            "VC" => 120,
            "VE" => 130,
            "VF" => 140,
            _ => throw new Iso8211Exception($"ASCII S-57 FSPT contains unsupported spatial record name '{name[..2]}'.")
        };
        if (!uint.TryParse(name.AsSpan(2, 10), NumberStyles.None, CultureInfo.InvariantCulture, out var recordId) ||
            recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("ASCII S-57 FSPT contains an invalid spatial record ID.");
        for (var i = 12; i < data.Length; i++)
            if (data[i] > 0x7E || data[i] < 0x20)
                throw new Iso8211Exception("ASCII S-57 FSPT contains a non-printable indicator.");
        return new S57FeatureSpatialPointer(
            new S57SpatialRecordReference(code, recordId),
            ReadOrientation((char)data[12]),
            ReadUsage((char)data[13]),
            ReadMasking((char)data[14]));
    }

    private static S57PointerOrientation ReadOrientation(byte value) => value switch
    {
        1 or (byte)'F' => S57PointerOrientation.Forward,
        2 or (byte)'R' => S57PointerOrientation.Reverse,
        255 or (byte)'N' => S57PointerOrientation.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT orientation value {value}.")
    };

    private static S57PointerUsage ReadUsage(byte value) => value switch
    {
        1 or (byte)'E' => S57PointerUsage.Exterior,
        2 or (byte)'I' => S57PointerUsage.Interior,
        3 or (byte)'C' => S57PointerUsage.ExteriorTruncated,
        255 or (byte)'N' => S57PointerUsage.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT usage value {value}.")
    };

    private static S57PointerMasking ReadMasking(byte value) => value switch
    {
        1 or (byte)'M' => S57PointerMasking.Mask,
        2 or (byte)'S' => S57PointerMasking.Show,
        255 or (byte)'N' => S57PointerMasking.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT masking value {value}.")
    };

    private static S57PointerOrientation ReadOrientation(char value) => value switch
    {
        'F' => S57PointerOrientation.Forward,
        'R' => S57PointerOrientation.Reverse,
        'N' => S57PointerOrientation.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT orientation value '{value}'.")
    };

    private static S57PointerUsage ReadUsage(char value) => value switch
    {
        'E' => S57PointerUsage.Exterior,
        'I' => S57PointerUsage.Interior,
        'C' => S57PointerUsage.ExteriorTruncated,
        'N' => S57PointerUsage.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT usage value '{value}'.")
    };

    private static S57PointerMasking ReadMasking(char value) => value switch
    {
        'M' => S57PointerMasking.Mask,
        'S' => S57PointerMasking.Show,
        'N' => S57PointerMasking.Null,
        _ => throw new Iso8211Exception($"Invalid S-57 FSPT masking value '{value}'.")
    };
}
