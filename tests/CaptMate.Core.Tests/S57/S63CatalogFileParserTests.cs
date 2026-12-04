using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63CatalogFileParserTests
{
    [Fact]
    public void ParseComment_ReadsBaseCellDsid()
    {
        var info = S63CatalogFileParser.ParseComment(
            "GB61032A.000",
            "VERSION=1.0,EDTN=3,UPDN=0,UADT=20251101,ISDT=20251105;");
        Assert.Equal("GB61032A", info.CellName);
        Assert.Equal((ushort)3, info.Edition);
        Assert.Equal((ushort)0, info.UpdateNumber);
        Assert.Equal(new DateOnly(2025, 11, 1), info.UpdateApplicationDate);
        Assert.Equal(new DateOnly(2025, 11, 5), info.IssueDate);
    }

    [Fact]
    public void Parse_ReadsCatdFromIso8211AndSkipsDdr()
    {
        var payload = new List<byte> { 1, 0, 0, 0, 1 };
        foreach (var value in new[] { "GB61032A.000", "", "", "1", "VERSION=1.0,EDTN=3,UPDN=0,UADT=20251101,ISDT=20251105;" })
        {
            payload.AddRange(System.Text.Encoding.ASCII.GetBytes(value));
            payload.Add(0x1F);
        }
        payload.RemoveAt(payload.Count - 1);
        using var stream = new MemoryStream(BuildRecord(payload, 'L').Concat(BuildRecord(payload, 'D')).ToArray());
        var cell = Assert.Single(S63CatalogFileParser.Parse(stream)).Value;
        Assert.Equal("GB61032A", cell.CellName);
    }

    [Fact]
    public void ParseComment_ReadsUpdateCellIssueDate()
    {
        var info = S63CatalogFileParser.ParseComment(
            "GB61032A.002",
            "VERSION=1.0,EDTN=3,UPDN=2,ISDT=20251115;");
        Assert.Null(info.UpdateApplicationDate);
        Assert.Equal((ushort)2, info.UpdateNumber);
        Assert.Equal(new DateOnly(2025, 11, 15), info.IssueDate);
    }

    private static byte[] BuildRecord(List<byte> payload, char recordIdentifier)
    {
        var field = payload.Concat(new byte[] { 0x1E }).ToArray();
        var directory = System.Text.Encoding.ASCII.GetBytes("CATD" + field.Length.ToString("D4") + "0000");
        var baseAddress = 24 + directory.Length + 1;
        var recordLength = baseAddress + field.Length + 1;
        var leader = System.Text.Encoding.ASCII.GetBytes(recordLength.ToString("D5") + "3" + recordIdentifier + " 10" + "00" + baseAddress.ToString("D5") + "   " + "444 ");
        return leader.Concat(directory).Concat(new byte[] { 0x1E }).Concat(field).Concat(new byte[] { 0x1D }).ToArray();
    }

    [Fact]
    public void ParseComment_RejectsMissingIssueDate()
    {
        Assert.Throws<InvalidDataException>(() =>
            S63CatalogFileParser.ParseComment("GB61032A.000", "VERSION=1.0,EDTN=1,UPDN=0;"));
    }
}
