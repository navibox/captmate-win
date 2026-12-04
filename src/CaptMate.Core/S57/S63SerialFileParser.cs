namespace CaptMate.Core.S57;

public sealed record S63SerialInfo(
    string DataServerId,
    string WeekOfIssue,
    DateOnly DateOfIssue,
    string ExchangeSetType,
    string FormatVersion,
    string ExchangeSetNumber);

/// <summary>Parses the fixed-width SERIAL.ENC record from an S-63 exchange set.</summary>
public static class S63SerialFileParser
{
    public static S63SerialInfo Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length != 44 || data[41] != 0x0B || data[42] != 0x0D || data[43] != 0x0A)
            throw new InvalidDataException("SERIAL.ENC must contain its 41-byte fixed record and 0B0D0A terminator.");

        var text = System.Text.Encoding.ASCII.GetString(data[..41]);
        var serverId = text[..2];
        var week = text.Substring(2, 10).Trim();
        if (!DateOnly.TryParseExact(text.Substring(12, 8), "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var issueDate))
            throw new InvalidDataException("SERIAL.ENC contains an invalid issue date.");

        var exchangeType = text.Substring(20, 10).Trim();
        if (exchangeType is not ("BASE" or "UPDATE"))
            throw new InvalidDataException("SERIAL.ENC exchange set type must be BASE or UPDATE.");

        var version = text.Substring(30, 5);
        var exchangeNumber = text.Substring(35, 6);
        return new S63SerialInfo(serverId, week, issueDate, exchangeType, version, exchangeNumber);
    }

    public static S63SerialInfo Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Parse(buffer.ToArray());
    }
}
