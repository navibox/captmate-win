using System.Text;
using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class EncChartReaderTests
{
    [Fact]
    public void Read_SkipsIso8211DdrRecords()
    {
        var fieldData = new byte[] { 0x41, 0x42, 0x1E };
        var directory = Encoding.ASCII.GetBytes("FRID" + fieldData.Length.ToString("D4") + "0000");
        var baseAddress = 24 + directory.Length + 1;
        var recordLength = baseAddress + fieldData.Length + 1;
        var leader = Encoding.ASCII.GetBytes(recordLength.ToString("D5") + "3L 10" + "00" +
            baseAddress.ToString("D5") + "   " + "4404");
        var ddrRecord = leader.Concat(directory).Concat(new byte[] { 0x1E })
            .Concat(fieldData).Concat(new byte[] { 0x1D }).ToArray();
        using var stream = new MemoryStream(ddrRecord);

        var chart = new EncChartReader().Read(stream);

        Assert.Empty(chart.Features);
        Assert.Empty(chart.SpatialObjects);
    }
}
