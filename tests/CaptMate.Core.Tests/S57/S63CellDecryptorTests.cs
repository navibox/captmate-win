using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class S63CellDecryptorTests
{
    [Fact]
    public void DecryptCellKey_MatchesIhoS63Edition12Example()
    {
        const string hardwareId = "3132333438";
        var key1 = S63CellDecryptor.DecryptCellKey("BEB9BFE3C7C6CE68", hardwareId);
        var key2 = S63CellDecryptor.DecryptCellKey("B16411FD09F96982", hardwareId);
        Assert.Equal("C1CB518E9C", Convert.ToHexString(key1));
        Assert.Equal("421571CC66", Convert.ToHexString(key2));
    }

    [Fact]
    public void ValidateChecksum_AcceptsIhoS63ExamplePermit()
    {
        var permit = new S63Permit(
            "NO4D0613", "20000830",
            "BEB9BFE3C7C6CE68", "B16411FD09F96982", "795C77B204F54D48",
            0, "5", "PM");
        Assert.True(S63CellDecryptor.ValidateChecksum(permit, "3132333438"));
    }
}
