using System.Text;
using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63SerialFileParserTests
{
    [Fact]
    public void Parse_ReadsFixedWidthSerialRecord()
    {
        var data = Encoding.ASCII.GetBytes("PR" + "WK15-99   " + "19990414" + "BASE      " + "02.00" + "B02X03");
        var record = new byte[data.Length + 3];
        data.CopyTo(record, 0);
        record[^3] = 0x0B; record[^2] = 0x0D; record[^1] = 0x0A;
        var serial = S63SerialFileParser.Parse(record);
        Assert.Equal("PR", serial.DataServerId);
        Assert.Equal(new DateOnly(1999, 4, 14), serial.DateOfIssue);
        Assert.Equal("BASE", serial.ExchangeSetType);
        Assert.Equal("B02X03", serial.ExchangeSetNumber);
    }
}
