using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63CellValidatorTests
{
    [Fact]
    public void ParsePermitFile_ReadsEncSectionAndCellKeyFields()
    {
        const string file = ":DATE 20261204 10:00\\n:VERSION 2\\n:ENC\\nNO4D061320000830BEB9BFE3C7C6CE68B16411FD09F96982795C77B204F54D48,0,,PM,Test permit\\n:ECS\\n";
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
        var permit = new S63Permit("GB123456", "2", "0", "20991231", null);
        Assert.True(S63CellValidator.ValidatePermit(permit, "GB123456", new DateOnly(2026, 1, 1)).IsValid);
    }

    [Fact]
    public void ValidatePermit_RejectsCellMismatchAndExpiredPermit()
    {
        var permit = new S63Permit("GB123456", "2", "0", "20200101", null);
        var result = S63CellValidator.ValidatePermit(permit, "US123456", new DateOnly(2026, 1, 1));
        Assert.False(result.IsValid);
        Assert.Collection(result.Errors, _ => { }, _ => { });
    }
}
