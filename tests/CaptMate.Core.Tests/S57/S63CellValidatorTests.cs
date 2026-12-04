using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63CellValidatorTests
{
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
