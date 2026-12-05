using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63CellValidatorTests
{
    [Fact]
    public void ParsePermitFile_ReadsEncSectionAndCellKeyFields()
    {
        const string file = """
:DATE 20261204 10:00
:VERSION 2
:ENC
NO4D061320000830BEB9BFE3C7C6CE68B16411FD09F96982795C77B204F54D48,0,,PM,Test permit
:ECS
""";
        using var reader = new StringReader(file);
        var permit = Assert.Single(S63PermitFileParser.Parse(reader));
        Assert.Equal("NO4D0613", permit.CellName);
        Assert.Equal("20000830", permit.ExpiryDate);
        Assert.Equal("BEB9BFE3C7C6CE68", permit.EncryptedCellKey1);
        Assert.Equal("B16411FD09F96982", permit.EncryptedCellKey2);
        Assert.Equal(0, permit.ServiceLevelIndicator);
    }

    [Fact]
    public void ValidatePermit_AcceptsMatchingUnexpiredPermit()
    {
        var permit = new S63Permit("GB123456", "20991231");
        Assert.True(S63CellValidator.ValidatePermit(permit, "GB123456").IsValid);
    }

    [Fact]
    public void ValidatePermit_RejectsDataServerMismatch()
    {
        var permit = new S63Permit("GB123456", "20991231", ServiceLevelIndicator: 0, DataServerId: "PM");
        var result = S63CellValidator.ValidatePermit(permit, "GB123456", "PR");
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("Data Server ID"));
    }

    [Fact]
    public void ValidatePermit_AllowsExpiredPermitForViewOnlyHandling()
    {
        var permit = new S63Permit("GB123456", "20200101");
        Assert.True(S63CellValidator.ValidatePermit(permit, "GB123456").IsValid);
    }

    [Fact]
    public void ValidatePermit_RejectsCellMismatch()
    {
        var permit = new S63Permit("GB123456", "20200101");
        var result = S63CellValidator.ValidatePermit(permit, "US123456");
        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
    }
}
