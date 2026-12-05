using System.Globalization;
using System.Text;

namespace CaptMate.Core.Iso8211;

/// <summary>Reads ISO/IEC 8211 records using the standard 24-byte leader and directory.</summary>
public sealed class Iso8211Reader
{
    public const int LeaderLength = 24;
    public const byte FieldTerminator = 0x1E;
    public const byte RecordTerminator = 0x1D;
    public const int DefaultMaximumRecordLength = 256 * 1024 * 1024;

    private readonly int _maximumRecordLength;

    public Iso8211Reader(int maximumRecordLength = DefaultMaximumRecordLength)
    {
        if (maximumRecordLength < LeaderLength + 1)
            throw new ArgumentOutOfRangeException(nameof(maximumRecordLength));
        _maximumRecordLength = maximumRecordLength;
    }

    public Iso8211Record ReadRecord(ReadOnlySpan<byte> source)
    {
        if (source.Length < LeaderLength)
            throw new InvalidDataException("ISO 8211 record is shorter than its leader.");

        var declaredRecordLength = ParseNumber(source[..5], "record length");
        // Zero is the ISO 8211 extended-record indicator. ReadRecords supplies the exact framed length.
        var baseAddress = ParseNumber(source.Slice(12, 5), "base address");
        var fieldControlLength = ParseOptionalNumber(source.Slice(10, 2), "field control length");
        if (baseAddress < LeaderLength + 1 || baseAddress > source.Length || baseAddress > _maximumRecordLength)
            throw new InvalidDataException("ISO 8211 base address is invalid.");
        var recordLength = declaredRecordLength == 0
            ? ComputeExtendedRecordLength(source[..LeaderLength], source.Slice(LeaderLength, baseAddress - LeaderLength))
            : declaredRecordLength;

        if (recordLength > _maximumRecordLength || recordLength > source.Length ||
            recordLength < LeaderLength + 1)
            throw new InvalidDataException("ISO 8211 record length is outside the permitted buffer bounds.");
        if (baseAddress < LeaderLength + 1 || baseAddress >= recordLength)
            throw new InvalidDataException("ISO 8211 base address is invalid.");
        if (source[baseAddress - 1] != FieldTerminator)
            throw new InvalidDataException("ISO 8211 directory terminator is missing.");
        if (source[recordLength - 1] != RecordTerminator)
            throw new InvalidDataException("ISO 8211 record terminator is missing.");

        var entryMap = source.Slice(20, 4);
        var lengthWidth = ParseWidth(entryMap[0], "field length");
        var positionWidth = ParseWidth(entryMap[1], "field position");
        var reservedWidth = ParseReservedWidth(entryMap[2]);
        var tagWidth = ParseTagWidth(entryMap[3]);
        var entryWidth = checked(tagWidth + lengthWidth + positionWidth + reservedWidth);
        var directoryStart = LeaderLength;
        var directoryBytes = source.Slice(directoryStart, baseAddress - directoryStart - 1);
        if (directoryBytes.Length % entryWidth != 0)
            throw new InvalidDataException("ISO 8211 directory has a partial entry.");

        var entries = new List<Iso8211DirectoryEntry>();
        var occurrences = new List<Iso8211Field>();
        var fields = new Dictionary<string, Iso8211Field>(StringComparer.Ordinal);
        for (var offset = 0; offset < directoryBytes.Length; offset += entryWidth)
        {
            var tag = Encoding.ASCII.GetString(directoryBytes.Slice(offset, tagWidth));
            if (string.IsNullOrWhiteSpace(tag) || tag.Any(char.IsControl))
                throw new InvalidDataException("ISO 8211 directory contains an invalid field tag.");
            var length = ParseNumber(directoryBytes.Slice(offset + tagWidth, lengthWidth), "field length");
            var position = ParseNumber(directoryBytes.Slice(offset + tagWidth + lengthWidth, positionWidth), "field position");

            int fieldStart;
            int fieldEnd;
            try
            {
                fieldStart = checked(baseAddress + position);
                fieldEnd = checked(fieldStart + length);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"ISO 8211 field '{tag}' has an overflowing directory range.", ex);
            }
            if (length < 1 || fieldStart < baseAddress || fieldEnd > recordLength - 1)
                throw new InvalidDataException($"ISO 8211 field '{tag}' exceeds record boundaries.");

            var data = source.Slice(fieldStart, length);
            if (data[^1] != FieldTerminator)
                throw new InvalidDataException($"ISO 8211 field '{tag}' has no field terminator.");

            var payload = data[..^1];
            if (payload.Length < fieldControlLength)
                throw new InvalidDataException($"ISO 8211 field '{tag}' is shorter than its field controls.");

            var field = new Iso8211Field(tag, payload[fieldControlLength..].ToArray());
            entries.Add(new Iso8211DirectoryEntry(tag, length, position));
            occurrences.Add(field);
            fields.TryAdd(tag, field);
        }

        return new Iso8211Record(recordLength, baseAddress, fieldControlLength, entries, fields)
        {
            LeaderIdentifier = (char)source[6],
            FieldOccurrences = occurrences
        };
    }

    public IReadOnlyList<Iso8211Record> ReadRecords(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var records = new List<Iso8211Record>();
        var leader = new byte[LeaderLength];
        while (true)
        {
            var first = stream.ReadByte();
            if (first < 0)
                return records;

            leader[0] = (byte)first;
            ReadExactly(stream, leader.AsSpan(1));
            var length = ParseNumber(leader.AsSpan(0, 5), "record length");
            if (length == 0)
            {
                var baseAddress = ParseNumber(leader.AsSpan(12, 5), "base address");
                if (baseAddress < LeaderLength + 1 || baseAddress > _maximumRecordLength)
                    throw new InvalidDataException("ISO 8211 extended record base address is invalid.");

                var directory = new byte[baseAddress - LeaderLength];
                ReadExactly(stream, directory);
                length = ComputeExtendedRecordLength(leader, directory);
                if (length > _maximumRecordLength)
                    throw new InvalidDataException("ISO 8211 extended record exceeds the configured size limit.");
                var extendedRecord = new byte[length];
                leader.CopyTo(extendedRecord, 0);
                directory.CopyTo(extendedRecord, LeaderLength);
                ReadExactly(stream, extendedRecord.AsSpan(baseAddress));
                records.Add(ReadRecord(extendedRecord));
                continue;
            }
            if (length < LeaderLength + 1 || length > _maximumRecordLength)
                throw new InvalidDataException("ISO 8211 record length is invalid or exceeds the configured size limit.");

            var record = new byte[length];
            leader.CopyTo(record, 0);
            ReadExactly(stream, record.AsSpan(LeaderLength));
            records.Add(ReadRecord(record));
        }
    }

    private static int ComputeExtendedRecordLength(ReadOnlySpan<byte> leader, ReadOnlySpan<byte> directory)
    {
        var baseAddress = ParseNumber(leader.Slice(12, 5), "base address");
        const int directoryStart = 0;
        if (directory.Length == 0 || directory[^1] != FieldTerminator)
            throw new InvalidDataException("ISO 8211 extended record directory terminator is missing.");

        var entryMap = leader.Slice(20, 4);
        var lengthWidth = ParseWidth(entryMap[0], "field length");
        var positionWidth = ParseWidth(entryMap[1], "field position");
        var reservedWidth = ParseReservedWidth(entryMap[2]);
        var tagWidth = ParseTagWidth(entryMap[3]);
        var entryWidth = checked(tagWidth + lengthWidth + positionWidth + reservedWidth);
        var entries = directory[directoryStart..^1];
        if (entries.Length % entryWidth != 0)
            throw new InvalidDataException("ISO 8211 extended record directory has a partial entry.");

        var maxFieldEnd = 0;
        for (var offset = 0; offset < entries.Length; offset += entryWidth)
        {
            var length = ParseNumber(entries.Slice(offset + tagWidth, lengthWidth), "field length");
            var position = ParseNumber(entries.Slice(offset + tagWidth + lengthWidth, positionWidth), "field position");
            if (length < 1 || position < 0)
                throw new InvalidDataException("ISO 8211 extended record contains an invalid field directory entry.");
            maxFieldEnd = Math.Max(maxFieldEnd, checked(position + length));
        }

        return checked(baseAddress + maxFieldEnd + 1);
    }

    private static int ParseWidth(byte value, string name)
    {
        var width = value - (byte)'0';
        if (width is < 1 or > 9)
            throw new InvalidDataException($"ISO 8211 {name} width is invalid.");
        return width;
    }

    private static int ParseReservedWidth(byte value)
    {
        if (value != (byte)'0')
            throw new InvalidDataException("ISO 8211 reserved entry-map width must be zero.");
        return 0;
    }

    private static int ParseTagWidth(byte value)
    {
        var width = value - (byte)'0';
        if (width is < 1 or > 7)
            throw new InvalidDataException("ISO 8211 field tag width must be between one and seven.");
        return width;
    }

    private static int ParseOptionalNumber(ReadOnlySpan<byte> value, string name)
    {
        if (value.IndexOfAnyExcept((byte)' ') < 0)
            return 0;
        return ParseNumber(value, name);
    }

    private static int ParseNumber(ReadOnlySpan<byte> value, string name)
    {
        var text = Encoding.ASCII.GetString(value);
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            throw new InvalidDataException($"ISO 8211 {name} is not numeric.");
        return parsed;
    }

    private static void ReadExactly(Stream stream, Span<byte> destination)
    {
        while (!destination.IsEmpty)
        {
            var read = stream.Read(destination);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of ISO 8211 stream.");
            destination = destination[read..];
        }
    }
}
