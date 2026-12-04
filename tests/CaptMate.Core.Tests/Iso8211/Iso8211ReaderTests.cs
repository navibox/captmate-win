using System.Text;
using CaptMate.Core.Iso8211;

namespace CaptMate.Core.Tests.Iso8211;

public sealed class Iso8211ReaderTests
{
    [Fact]
    public void ReadRecord_ParsesLeaderDirectoryAndField()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x41, 0x42, 0x1E })]);
        var record = new Iso8211Reader().ReadRecord(bytes);
        Assert.Equal('D', record.LeaderIdentifier);
        Assert.Single(record.Directory);
        Assert.Equal("AB", Encoding.ASCII.GetString(record.GetRequiredField("0001").Data.Span));
    }

    [Fact]
    public void ReadRecord_SkipsLeaderDefinedFieldControlBytes()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x43, 0x44, 0x1E })], fieldControlLength: 2,
            fieldControlBytes: new byte[] { 0x30, 0x31 });
        var record = new Iso8211Reader().ReadRecord(bytes);
        Assert.Equal("CD", Encoding.ASCII.GetString(record.GetRequiredField("0001").Data.Span));
        Assert.Equal(2, record.FieldControlLength);
    }

    [Fact]
    public void ReadRecord_PreservesRepeatedFieldTags()
    {
        var bytes = BuildRecord([
            ("0001", new byte[] { 0x41, 0x1E }),
            ("0001", new byte[] { 0x42, 0x1E })]);
        var record = new Iso8211Reader().ReadRecord(bytes);
        Assert.Equal(2, record.GetFields("0001").Count);
        Assert.Equal("A", Encoding.ASCII.GetString(record.GetFields("0001")[0].Span));
        Assert.Equal("B", Encoding.ASCII.GetString(record.GetFields("0001")[1].Span));
    }

    [Fact]
    public void ReadRecords_SupportsRecordsWithZeroLengthLeader()
    {
        var payload = new byte[100_000];
        payload[0] = 0x41;
        var field = payload.Concat(new byte[] { Iso8211Reader.FieldTerminator }).ToArray();
        var directory = Encoding.ASCII.GetBytes("0001" + field.Length.ToString("D6") + "0000");
        var baseAddress = 24 + directory.Length + 1;
        var recordLength = baseAddress + field.Length + 1;
        var leader = Encoding.ASCII.GetBytes("00000" + "3D 10" + "00" + baseAddress.ToString("D5") + "   " + "6404");
        var bytes = leader.Concat(directory).Concat(new byte[] { 0x1E }).Concat(field)
            .Concat(new byte[] { Iso8211Reader.RecordTerminator }).ToArray();
        using var stream = new MemoryStream(bytes);
        var record = Assert.Single(new Iso8211Reader().ReadRecords(stream));
        Assert.Equal(recordLength, record.RecordLength);
        Assert.Equal(100_000, record.GetRequiredField("0001").Data.Length);
    }

    [Fact]
    public void ReadRecord_DeterminesExtendedRecordLengthFromDirectory()
    {
        var payload = new byte[100_000];
        var field = payload.Concat(new byte[] { Iso8211Reader.FieldTerminator }).ToArray();
        var directory = Encoding.ASCII.GetBytes("0001" + field.Length.ToString("D6") + "0000");
        var baseAddress = 24 + directory.Length + 1;
        var recordLength = baseAddress + field.Length + 1;
        var leader = Encoding.ASCII.GetBytes("00000" + "3D 10" + "00" + baseAddress.ToString("D5") + "   " + "6404");
        var record = leader.Concat(directory).Concat(new byte[] { Iso8211Reader.FieldTerminator })
            .Concat(field).Concat(new byte[] { Iso8211Reader.RecordTerminator }).ToArray();
        var withTrailingBytes = record.Concat(new byte[] { 0x55, 0x66 }).ToArray();

        var decoded = new Iso8211Reader().ReadRecord(withTrailingBytes);

        Assert.Equal(recordLength, decoded.RecordLength);
        Assert.Equal(payload.Length, decoded.GetRequiredField("0001").Data.Length);
    }

    [Fact]
    public void ReadRecord_AcceptsBlankDataRecordFieldControlLength()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x41, Iso8211Reader.FieldTerminator })]);
        bytes[10] = (byte)' ';
        bytes[11] = (byte)' ';

        var record = new Iso8211Reader().ReadRecord(bytes);

        Assert.Equal(0, record.FieldControlLength);
        Assert.Equal("A", Encoding.ASCII.GetString(record.GetRequiredField("0001").Span));
    }

    [Fact]
    public void ReadRecord_RejectsInvalidExtendedRecordBaseAddress()
    {
        var leader = Encoding.ASCII.GetBytes("00000" + "3D 10" + "00" + "00001" + "   " + "6404");
        Assert.Throws<InvalidDataException>(() => new Iso8211Reader().ReadRecord(leader));
    }

    [Fact]
    public void ReadRecord_RejectsInvalidEntryMapReservedAndTagWidths()
    {
        var reserved = BuildRecord([("0001", new byte[] { 0x41, Iso8211Reader.FieldTerminator })]);
        reserved[22] = (byte)'1';
        Assert.Throws<InvalidDataException>(() => new Iso8211Reader().ReadRecord(reserved));

        var tagWidth = BuildRecord([("0001", new byte[] { 0x41, Iso8211Reader.FieldTerminator })]);
        tagWidth[23] = (byte)'8';
        Assert.Throws<InvalidDataException>(() => new Iso8211Reader().ReadRecord(tagWidth));
    }

    [Fact]
    public void ReadRecord_RejectsInvalidTerminator()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x41, Iso8211Reader.FieldTerminator })]);
        bytes[^1] = 0;
        Assert.Throws<InvalidDataException>(() => new Iso8211Reader().ReadRecord(bytes));
    }

    [Fact]
    public void ReadRecords_RejectsTruncatedRecord()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x41, Iso8211Reader.FieldTerminator })]);
        using var stream = new MemoryStream(bytes[..^2]);
        Assert.Throws<EndOfStreamException>(() => new Iso8211Reader().ReadRecords(stream));
    }

    private static byte[] BuildRecord(
        (string Tag, byte[] Data)[] fields,
        int fieldControlLength = 0,
        byte[]? fieldControlBytes = null)
    {
        fieldControlBytes ??= [];
        if (fieldControlBytes.Length != fieldControlLength)
            throw new ArgumentException("Field control bytes must match the declared length.");
        var directory = string.Concat(fields.Select((field, index) =>
            field.Tag + (field.Data.Length + fieldControlLength).ToString("D4") +
            (fields.Take(index).Sum(item => item.Data.Length + fieldControlLength)).ToString("D4")));
        var baseAddress = 24 + directory.Length + 1;
        var fieldArea = fields.SelectMany(field => fieldControlBytes.Concat(field.Data)).ToArray();
        var length = baseAddress + fieldArea.Length + 1;
        var leader = new StringBuilder(length.ToString("D5"));
        leader.Append("3D 10");
        leader.Append(fieldControlLength.ToString("D2"));
        leader.Append(baseAddress.ToString("D5"));
        leader.Append("   ");
        leader.Append("4404");
        var result = Encoding.ASCII.GetBytes(leader.ToString());
        return [.. result, .. Encoding.ASCII.GetBytes(directory),
            Iso8211Reader.FieldTerminator, .. fieldArea, Iso8211Reader.RecordTerminator];
    }
}
