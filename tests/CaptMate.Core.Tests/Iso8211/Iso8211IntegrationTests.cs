using System.Text;
using CaptMate.Core.Iso8211;

namespace CaptMate.Core.Tests.Iso8211;

public sealed class Iso8211IntegrationTests
{
    [Fact]
    public void ReadRecords_ParsesExtendedRecordWithZeroLengthLeader()
    {
        var field = new byte[] { 0x41, Iso8211Reader.FieldTerminator };
        var directory = Encoding.ASCII.GetBytes("0001" + field.Length.ToString("D6") + "0000");
        var baseAddress = 24 + directory.Length + 1;
        var leader = Encoding.ASCII.GetBytes("00000" + "3D 10" + "00" +
            baseAddress.ToString("D5") + "   " + "464 ");
        var recordBytes = leader.Concat(directory).Concat(new byte[] { Iso8211Reader.FieldTerminator })
            .Concat(field).Concat(new byte[] { Iso8211Reader.RecordTerminator }).ToArray();

        using var stream = new MemoryStream(recordBytes);
        var record = Assert.Single(new Iso8211Reader().ReadRecords(stream));
        Assert.Equal("A", Encoding.ASCII.GetString(record.GetRequiredField("0001").Span));
    }

    [Fact]
    public void ReadRecord_RejectsRecordAboveConfiguredLimit()
    {
        var reader = new Iso8211Reader(maximumRecordLength: 64);
        var bytes = new byte[65];
        Encoding.ASCII.GetBytes("00065").CopyTo(bytes, 0);
        Assert.Throws<InvalidDataException>(() => reader.ReadRecord(bytes));
    }

    [Fact]
    public void ReadRecord_SkipsFieldControlBytesAtStartOfEachField()
    {
        var bytes = BuildRecord([("0001", new byte[] { 0x43, 0x44, 0x1E })],
            fieldControlLength: 2, fieldControlBytes: new byte[] { 0x30, 0x31 });
        var record = new Iso8211Reader().ReadRecord(bytes);
        Assert.Equal("CD", Encoding.ASCII.GetString(record.GetRequiredField("0001").Span));
    }

    private static byte[] BuildRecord((string Tag, byte[] Data)[] fields,
        int fieldControlLength = 0, byte[]? fieldControlBytes = null)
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
        leader.Append("444 ");
        return [.. Encoding.ASCII.GetBytes(leader.ToString()), .. Encoding.ASCII.GetBytes(directory),
            Iso8211Reader.FieldTerminator, .. fieldArea, Iso8211Reader.RecordTerminator];
    }
}
