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
}
