using CaptMate.Core.Models;

namespace CaptMate.Core.Parsing;

/// <summary>
/// Decodes selected AIS six-bit payload message types. Unsupported message types
/// are reported explicitly rather than guessed or partially interpreted.
/// </summary>
public static class AisPayloadDecoder
{
    private const string SixBitTextTable = "@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_ !\"#$%&'()*+,-./0123456789:;<=>?";

    public static bool TryDecode(
        AisAssembledMessage message,
        out AisDecodedMessage? decoded,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(message);
        decoded = null;
        error = null;

        if (message.FillBits is < 0 or > 5)
            return Fail("AIS fill-bit count must be between 0 and 5.", out error);

        var bits = new List<byte>(message.Payload.Length * 6);
        foreach (var character in message.Payload)
        {
            int value = character switch
            {
                >= (char)48 and <= (char)87 => character - 48,
                >= (char)96 and <= (char)119 => character - 56,
                _ => -1
            };

            if (value < 0)
                return Fail("AIS payload contains an invalid armored character.", out error);

            for (var bit = 5; bit >= 0; bit--)
                bits.Add((byte)((value >> bit) & 1));
        }

        if (message.FillBits > bits.Count)
            return Fail("AIS fill-bit count exceeds payload length.", out error);
        if (message.FillBits > 0 &&
            bits.Skip(bits.Count - message.FillBits).Any(bit => bit != 0))
            return Fail("AIS fill bits must be zero.", out error);

        bits.RemoveRange(bits.Count - message.FillBits, message.FillBits);
        if (bits.Count < 38)
            return Fail("AIS payload is too short to contain a message type and MMSI.", out error);

        var type = (int)ReadUnsigned(bits, 0, 6);
        var mmsi = (uint)ReadUnsigned(bits, 8, 30);

        switch (type)
        {
            case 1:
            case 2:
            case 3:
                if (bits.Count < 168)
                    return Fail("Class A position report must contain at least 168 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    NavigationStatus: (int)ReadUnsigned(bits, 38, 4),
                    RateOfTurnDegreesPerMinute: DecodeRateOfTurn(ReadSigned(bits, 42, 8)),
                    SpeedOverGroundKnots: DecodeSpeed(ReadUnsigned(bits, 50, 10)),
                    PositionAccuracy: ReadUnsigned(bits, 60, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 61, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 89, 27)),
                    CourseOverGroundDegrees: DecodeCourse(ReadUnsigned(bits, 116, 12)),
                    HeadingDegrees: DecodeHeading(ReadUnsigned(bits, 128, 9)));
                return true;

            case 18:
                if (bits.Count < 168)
                    return Fail("Class B position report must contain at least 168 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    SpeedOverGroundKnots: DecodeSpeed(ReadUnsigned(bits, 46, 10)),
                    PositionAccuracy: ReadUnsigned(bits, 56, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 57, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 85, 27)),
                    CourseOverGroundDegrees: DecodeCourse(ReadUnsigned(bits, 112, 12)),
                    HeadingDegrees: DecodeHeading(ReadUnsigned(bits, 124, 9)));
                return true;

            case 4:
            case 11:
                if (bits.Count < 168)
                    return Fail("Base station position report must contain at least 168 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    PositionAccuracy: ReadUnsigned(bits, 78, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 79, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 107, 27)));
                return true;

            case 9:
                if (bits.Count < 168)
                    return Fail("SAR aircraft position report must contain at least 168 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    SpeedOverGroundKnots: DecodeSpeed(ReadUnsigned(bits, 50, 10)),
                    PositionAccuracy: ReadUnsigned(bits, 60, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 61, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 89, 27)),
                    CourseOverGroundDegrees: DecodeCourse(ReadUnsigned(bits, 116, 12)));
                return true;

            case 21:
                if (bits.Count < 272)
                    return Fail("Aid-to-navigation report must contain at least 272 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    PositionAccuracy: ReadUnsigned(bits, 163, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 164, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 192, 27)),
                    Name: DecodeText(bits, 43, 120));
                return true;

            case 19:
                if (bits.Count < 312)
                    return Fail("Extended Class B position report must contain at least 312 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    SpeedOverGroundKnots: DecodeSpeed(ReadUnsigned(bits, 46, 10)),
                    PositionAccuracy: ReadUnsigned(bits, 56, 1) == 1,
                    LongitudeDegrees: DecodeLongitude(ReadSigned(bits, 57, 28)),
                    LatitudeDegrees: DecodeLatitude(ReadSigned(bits, 85, 27)),
                    CourseOverGroundDegrees: DecodeCourse(ReadUnsigned(bits, 112, 12)),
                    HeadingDegrees: DecodeHeading(ReadUnsigned(bits, 124, 9)),
                    Name: DecodeText(bits, 143, 120),
                    ShipType: (int)ReadUnsigned(bits, 263, 8));
                return true;

            case 5:
                if (bits.Count < 424)
                    return Fail("AIS static and voyage data message must contain at least 424 bits.", out error);

                decoded = new AisDecodedMessage(
                    type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                    CallSign: DecodeText(bits, 70, 42),
                    Name: DecodeText(bits, 112, 120),
                    ShipType: (int)ReadUnsigned(bits, 232, 8));
                return true;

            case 24:
                if (bits.Count < 168)
                    return Fail("Class B static data report must contain at least 168 bits.", out error);
                var partNumber = (int)ReadUnsigned(bits, 38, 2);
                if (partNumber == 0)
                {
                    decoded = new AisDecodedMessage(
                        type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                        Name: DecodeText(bits, 40, 120));
                    return true;
                }
                if (partNumber == 1)
                {
                    decoded = new AisDecodedMessage(
                        type, mmsi, message.Formatter, message.SourceId, message.ReceivedAt,
                        CallSign: DecodeText(bits, 90, 42),
                        ShipType: (int)ReadUnsigned(bits, 40, 8));
                    return true;
                }
                return Fail("Class B static data part number must be 0 or 1.", out error);

            default:
                return Fail($"AIS message type {type} is not supported yet.", out error);            default:
                return Fail($"AIS message type {type} is not supported yet.", out error);
        }
    }

    private static ulong ReadUnsigned(IReadOnlyList<byte> bits, int start, int length)
    {
        ulong value = 0;
        for (var i = 0; i < length; i++)
            value = (value << 1) | bits[start + i];
        return value;
    }

    private static long ReadSigned(IReadOnlyList<byte> bits, int start, int length)
    {
        var raw = ReadUnsigned(bits, start, length);
        var signBit = 1UL << (length - 1);
        return (raw & signBit) == 0
            ? (long)raw
            : (long)(raw - (1UL << length));
    }

    private static double? DecodeSpeed(ulong raw) =>
        raw == 1023 ? null : raw / 10.0;

    private static double? DecodeCourse(ulong raw) =>
        raw >= 3600 ? null : raw / 10.0;

    private static double? DecodeHeading(ulong raw) =>
        raw >= 360 ? null : raw;

    private static double? DecodeLongitude(long raw)
    {
        if (raw == 108600000) return null;
        var value = raw / 600000.0;
        return value is >= -180 and <= 180 ? value : null;
    }

    private static double? DecodeLatitude(long raw)
    {
        if (raw == 54600000) return null;
        var value = raw / 600000.0;
        return value is >= -90 and <= 90 ? value : null;
    }

    private static double? DecodeRateOfTurn(long raw)
    {
        if (raw is -128 or -127 or 127) return null;
        if (raw == 0) return 0;
        var magnitude = Math.Pow(Math.Abs(raw) / 4.733, 2);
        return Math.CopySign(magnitude, raw);
    }

    private static string DecodeText(IReadOnlyList<byte> bits, int start, int length)
    {
        var characters = new char[length / 6];
        for (var i = 0; i < characters.Length; i++)
        {
            var code = (int)ReadUnsigned(bits, start + i * 6, 6);
            characters[i] = SixBitTextTable[code];
        }

        return new string(characters).TrimEnd('@', ' ');
    }

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }
}

public sealed record AisDecodedMessage(
    int MessageType,
    uint Mmsi,
    string Formatter,
    string SourceId,
    DateTimeOffset ReceivedAt,
    int? NavigationStatus = null,
    double? RateOfTurnDegreesPerMinute = null,
    double? SpeedOverGroundKnots = null,
    bool? PositionAccuracy = null,
    double? LongitudeDegrees = null,
    double? LatitudeDegrees = null,
    double? CourseOverGroundDegrees = null,
    double? HeadingDegrees = null,
    string? CallSign = null,
    string? Name = null,
    int? ShipType = null);
