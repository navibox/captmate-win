using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63ProductsFileParserTests
{
    [Fact]
    public void Parse_ExtractsBaseAndLatestUpdateIssueDates()
    {
        const string file = """
:DATE 20261204 10:00
:VERSION 2
:CONTENT FULL
:ENC
GB61032A.000,20250101,2,20251115,7,725,49.0,-3.0,50.0,-2.0,,,,,,,,,,,,,,,,,,,,,1,1,0,0,B4,
:ECS
""";
        using var reader = new StringReader(file);
        var product = Assert.Single(S63ProductsFileParser.Parse(reader)).Value;
        Assert.Equal(new DateOnly(2025, 1, 1), product.BaseIssueDate);
        Assert.Equal(new DateOnly(2025, 11, 15), product.LatestIssueDate);
        Assert.Equal((ushort)7, product.LatestUpdateNumber);
        Assert.Equal((ushort)0, product.BaseCellUpdateNumber);
        Assert.True(product.IsCompressed);
        Assert.True(product.IsEncrypted);
    }

    [Fact]
    public void SignatureFileName_ReplacesNavigationPurposeDigit()
    {
        Assert.Equal("GBN1032A.002", S63SignatureFileName.FromCellFileName("GB61032A.002"));
    }
}
