using System.Text;
using CaptMate.Core.Iso8211;

namespace CaptMate.Core.Tests.Iso8211;

public sealed class Iso8211ReaderTests
{
    [Fact]
    public void ReadRecord_ParsesLeaderDirectoryAndField()
    {
        var bytes = BuildRecord("0001", [0x41, 0x42, Iso8211Reader.FieldTerminator]);
        var record = new Iso8211Reader().ReadRecord(bytes);
        Assert.Equal('D', record.LeaderIdentifier);
        Assert.Single(record.Directory);
        Assert.Equal("AB", Encoding.ASCII.GetString(record.GetRequiredField("0001").Data.Span));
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
        var leader = Encoding.ASCII.GetBytes("00000" + "3D 10" + "00" + baseAddress.ToString("D5") + "   " + "464 ");
        var bytes = leader.Concat(directory).Concat(new byte[] { 0x1E }).Concat(field)
            .Concat(new byte[] { Iso8211Reader.RecordTerminator }).ToArray();
        using var stream = new MemoryStream(bytes);
        var record = Assert.Single(new Iso8211Reader().ReadRecords(stream));
        Assert.Equal(recordLength, record.RecordLength);
        Assert.Equal(100_000, record.GetRequiredField("0001").Data.Length - 1);
    }

    [Fact]
    public void ReadRecord_RejectsInvalidTerminator()
    {
        var bytes = BuildRecord("0001", [0x41, Iso8211Reader.FieldTerminator]);
        bytes[^1] = 0;
        Assert.Throws<InvalidDataException>(() => new Iso8211Reader().ReadRecord(bytes));
    }

    private static byte[] BuildRecord(string tag, byte[] field)
    {
        var directory = tag + field.Length.ToString("D4") + "0000";
        var baseAddress = 24 + directory.Length + 1;
        var length = baseAddress + field.Length + 1;
        var leader = new StringBuilder(length.ToString("D5"));
        leader.Append("3"); leader.Append("D"); leader.Append(" "); leader.Append("1"); leader.Append("0");
        leader.Append("00"); leader.Append(baseAddress.ToString("D5"));
        leader.Append("   "); leader.Append("444 ");
        var result = Encoding.ASCII.GetBytes(leader.ToString() + directory + (char)0x1E);
        return [.. result, .. field, Iso8211Reader.RecordTerminator];
    }
}
