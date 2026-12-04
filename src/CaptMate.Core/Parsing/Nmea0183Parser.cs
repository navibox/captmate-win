using CaptMate.Core.Models;

namespace CaptMate.Core.Parsing;

/// <summary>
/// Parses one complete NMEA 0183 sentence. A checksum mismatch is reported on the
/// returned sentence so callers can log or display the bad input without trusting it.
/// </summary>
public static class Nmea0183Parser
{
    public static bool TryParse(
        string? input,
        out NmeaSentence? sentence,
        out string? error,
        string sourceId = "unknown",
        DateTimeOffset? receivedAt = null)
    {
        sentence = null;
        error = null;

        if (string.IsNullOrWhiteSpace(input))
            return Fail("Sentence is empty.", out error);

        var raw = input.Trim().TrimEnd('\r', '\n');
        if (raw.Length < 2 || (raw[0] != '$' && raw[0] != '!'))
            return Fail("Sentence must start with '$' or '!'.", out error);

        if (raw.Contains('\r') || raw.Contains('\n'))
            return Fail("Input must contain exactly one sentence line.", out error);

        var starIndex = raw.IndexOf('*');
        var hasChecksum = starIndex >= 0;
        var bodyEnd = hasChecksum ? starIndex : raw.Length;

        if (hasChecksum && (raw.Length - starIndex != 3 ||
                            !byte.TryParse(raw.AsSpan(starIndex + 1, 2),
                                System.Globalization.NumberStyles.HexNumber,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out _)))
            return Fail("Checksum must be exactly two hexadecimal characters after '*'.", out error);

        var payload = raw.AsSpan(1, bodyEnd - 1);
        var commaIndex = payload.IndexOf(',');
        var identifier = (commaIndex >= 0 ? payload[..commaIndex] : payload).ToString();

        if (identifier.Length < 4 || identifier.Any(c => !char.IsAsciiLetterOrDigit(c)))
            return Fail("Sentence identifier is missing or malformed.", out error);

        string talkerId;
        string formatter;
        if (identifier[0] == 'P')
        {
            talkerId = "P";
            formatter = identifier[1..];
        }
        else
        {
            if (identifier.Length < 5)
                return Fail("Standard sentence identifier must contain a two-character talker and formatter.", out error);

            talkerId = identifier[..2];
            formatter = identifier[2..];
        }

        var checksumStatus = NmeaChecksumStatus.NotPresent;
        if (hasChecksum)
        {
            var expected = ComputeChecksum(raw.AsSpan(1, starIndex - 1));
            var supplied = byte.Parse(raw.AsSpan(starIndex + 1, 2),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture);
            checksumStatus = expected == supplied
                ? NmeaChecksumStatus.Valid
                : NmeaChecksumStatus.Invalid;
        }

        var fields = commaIndex >= 0
            ? payload[(commaIndex + 1)..].ToString().Split(',', StringSplitOptions.None)
            : Array.Empty<string>();

        sentence = new NmeaSentence(
            raw, talkerId, formatter, fields, checksumStatus,
            receivedAt ?? DateTimeOffset.UtcNow, sourceId);

        return true;
    }

    public static byte ComputeChecksum(ReadOnlySpan<char> characters)
    {
        byte checksum = 0;
        foreach (var character in characters)
        {
            if (character > 0x7F)
                throw new ArgumentException("NMEA checksum input must be ASCII.", nameof(characters));

            checksum ^= (byte)character;
        }

        return checksum;
    }

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }
}
