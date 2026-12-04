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
    public void ParseComment_ReadsUpdateCellIssueDate()
    {
        var info = S63CatalogFileParser.ParseComment(
            "GB61032A.002",
            "VERSION=1.0,EDTN=3,UPDN=2,ISDT=20251115;");
        Assert.Null(info.UpdateApplicationDate);
        Assert.Equal((ushort)2, info.UpdateNumber);
        Assert.Equal(new DateOnly(2025, 11, 15), info.IssueDate);
    }

    [Fact]
    public void ParseComment_RejectsMissingIssueDate()
    {
        Assert.Throws<InvalidDataException>(() =>
            S63CatalogFileParser.ParseComment("GB61032A.000", "VERSION=1.0,EDTN=1,UPDN=0;"));
    }
}
