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
        Assert.Equal(1, record.Directory.Count);
        Assert.Equal("AB", Encoding.ASCII.GetString(record.GetRequiredField("0001").Data.Span));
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
        leader.Append("3"); leader.Append("L"); leader.Append(" "); leader.Append("1");
        leader.Append("00"); leader.Append(baseAddress.ToString("D5"));
        leader.Append("   "); leader.Append("    "); leader.Append(" "); leader.Append("3"); leader.Append("4"); leader.Append("0");
        var result = Encoding.ASCII.GetBytes(leader.ToString() + directory + (char)0x1E);
        return [.. result, .. field, Iso8211Reader.RecordTerminator];
    }
}
