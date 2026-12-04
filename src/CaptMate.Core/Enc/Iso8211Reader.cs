using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public sealed class Iso8211Exception : Exception
{
    public Iso8211Exception(string message) : base(message) { }
}

public sealed record Iso8211Field(string Tag, byte[] Data)
{
    public string ReadAscii() => Encoding.ASCII.GetString(Data);
}

public sealed record Iso8211Record(
    int RecordLength,
    char InterchangeLevel,
    char LeaderIdentifier,
    int FieldControlLength,
    int BaseAddress,
    IReadOnlyList<Iso8211Field> Fields)
{
    public bool IsDataDescriptiveRecord => LeaderIdentifier == 'L';
}

/// <summary>
/// Strict ISO 8211 record framing and directory reader. It deliberately does
/// not interpret S-57 field schemas, DDR definitions, or feature records.
/// </summary>
public sealed class Iso8211Reader : IDisposable
{
    private const byte FieldTerminator = 0x1E;
    private const byte RecordTerminator = 0x1D;
    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private bool _disposed;

    public Iso8211Reader(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) throw new ArgumentException("The ISO 8211 stream must be readable.", nameof(stream));
        _stream = stream;
        _leaveOpen = leaveOpen;
    }

    public Iso8211Record? ReadNext()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var leader = new byte[24];
        var first = _stream.ReadByte();
        if (first < 0) return null;
        leader[0] = (byte)first;
        ReadExactly(_stream, leader.AsSpan(1));

        var recordLength = ParseDigits(leader, 0, 5, "record length");
        if (recordLength < 25)
            throw new Iso8211Exception("ISO 8211 record length must include a 24-byte leader and a record terminator.");
        var record = new byte[recordLength];
        leader.CopyTo(record, 0);
        ReadExactly(_stream, record.AsSpan(24));

        if (record[^1] != RecordTerminator)
            throw new Iso8211Exception("ISO 8211 record is missing its record terminator.");

        if (leader[5] != (byte)' ' && leader[5] != (byte)'1' &&
            leader[5] != (byte)'2' && leader[5] != (byte)'3')
            throw new Iso8211Exception("ISO 8211 interchange level must be blank or 1, 2 or 3.");
        if (leader[6] != (byte)'D' && leader[6] != (byte)'L')
            throw new Iso8211Exception("ISO 8211 leader identifier must be D (data) or L (DDR).");

        var fieldControlLength = leader[10] == (byte)' ' && leader[11] == (byte)' '
            ? 0 : ParseDigits(leader, 10, 2, "field control length");
        var baseAddress = ParseDigits(leader, 12, 5, "base address");
        var fieldLengthWidth = ParseSingleDigit(leader, 20, "field length width");
        var fieldPositionWidth = ParseSingleDigit(leader, 21, "field position width");
        var fieldTagWidth = ParseSingleDigit(leader, 23, "field tag width");
        if (fieldLengthWidth is < 1 or > 9 || fieldPositionWidth is < 1 or > 9 ||
            fieldTagWidth is < 1 or > 9)
            throw new Iso8211Exception("ISO 8211 directory entry widths must be between 1 and 9.");
        if (fieldControlLength < 0 || baseAddress < 25 || baseAddress >= recordLength)
            throw new Iso8211Exception("ISO 8211 base address is outside the record.");
        var directoryEnd = baseAddress - 1;
        if (record[directoryEnd] != FieldTerminator)
            throw new Iso8211Exception("ISO 8211 directory is missing its field terminator.");

        var entryWidth = fieldTagWidth + fieldLengthWidth + fieldPositionWidth;
        var directoryBytes = directoryEnd - 24;
        if (directoryBytes < 0 || directoryBytes % entryWidth != 0)
            throw new Iso8211Exception("ISO 8211 directory length is not a whole number of entries.");

        var fields = new List<Iso8211Field>();
        var fieldRanges = new List<(int Start, int End, string Tag)>();
        for (var offset = 24; offset < directoryEnd; offset += entryWidth)
        {
            var tag = Encoding.ASCII.GetString(record, offset, fieldTagWidth);
            if (string.IsNullOrWhiteSpace(tag) || tag.Any(c => c < 0x21 || c > 0x7E))
                throw new Iso8211Exception("ISO 8211 directory contains an invalid field tag.");
            var lengthOffset = offset + fieldTagWidth;
            var fieldLength = ParseDigits(record, lengthOffset, fieldLengthWidth, $"field '{tag}' length");
            var position = ParseDigits(record, lengthOffset + fieldLengthWidth, fieldPositionWidth, $"field '{tag}' position");
            var start = checked(baseAddress + position);
            var end = checked(start + fieldLength);
            if (fieldLength < 1 || start < baseAddress || end > recordLength - 1)
                throw new Iso8211Exception($"ISO 8211 field '{tag}' points outside its record.");
            if (record[end - 1] != FieldTerminator)
                throw new Iso8211Exception($"ISO 8211 field '{tag}' is missing its field terminator.");
            if (fieldRanges.Any(range => start < range.End && range.Start < end))
                throw new Iso8211Exception($"ISO 8211 field '{tag}' overlaps another field in the record.");
            fieldRanges.Add((start, end, tag));
            var data = record.AsSpan(start, fieldLength - 1).ToArray();
            fields.Add(new Iso8211Field(tag, data));
        }

        return new Iso8211Record(recordLength, (char)leader[5], (char)leader[6],
            fieldControlLength, baseAddress, fields);
    }

    private static int ParseDigits(byte[] data, int offset, int length, string description)
    {
        var value = 0;
        for (var i = offset; i < offset + length; i++)
        {
            var digit = data[i];
            if (digit is < (byte)'0' or > (byte)'9')
                throw new Iso8211Exception($"ISO 8211 {description} contains a non-decimal character.");
            value = checked(value * 10 + digit - '0');
        }
        return value;
    }

    private static int ParseSingleDigit(byte[] data, int offset, string description) =>
        ParseDigits(data, offset, 1, description);

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var read = stream.Read(buffer);
            if (read == 0) throw new Iso8211Exception("ISO 8211 input ended inside a record.");
            buffer = buffer[read..];
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_leaveOpen) _stream.Dispose();
    }
}
