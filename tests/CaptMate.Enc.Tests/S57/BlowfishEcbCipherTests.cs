using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class BlowfishEcbCipherTests
{
    [Fact]
    public void EncryptBlock_MatchesPublishedBlowfishKnownAnswer()
    {
        var key = Convert.FromHexString("0000000000000000");
        var plaintext = Convert.FromHexString("0000000000000000");
        var ciphertext = BlowfishEcbCipher.EncryptBlock(plaintext, key);
        Assert.Equal("4EF997456198DD78", Convert.ToHexString(ciphertext));
        Assert.Equal(plaintext, BlowfishEcbCipher.DecryptBlock(ciphertext, key));
    }

    [Fact]
    public void DecryptBlocks_RoundTripsWholeBlocksWithoutPadding()
    {
        var key = Convert.FromHexString("C1CB518E9C");
        var plaintext = Convert.FromHexString("504B030400000000");
        var ciphertext = BlowfishEcbCipher.EncryptBlock(plaintext, key);
        Assert.Equal(plaintext, BlowfishEcbCipher.DecryptBlocks(ciphertext, key));
    }

    [Fact]
    public void DecryptBlocks_RoundTripsMultipleBlocksInPlace()
    {
        var key = Convert.FromHexString("C1CB518E9C");
        var plaintext = Convert.FromHexString("504B0304140000000000000000000000");
        var ciphertext = BlowfishEcbCipher.EncryptPadded(plaintext, key);
        var decrypted = BlowfishEcbCipher.DecryptBlocks(ciphertext, key);
        Assert.Equal(plaintext.Concat(Enumerable.Repeat((byte)8, 8)).ToArray(), decrypted);
    }

    [Fact]
    public void PaddedCipher_RoundTripsPartialBlock()
    {
        var key = Convert.FromHexString("3132333438");
        var plaintext = Convert.FromHexString("C1CB518E9C");
        var ciphertext = BlowfishEcbCipher.EncryptPadded(plaintext, key);
        Assert.Equal(plaintext, BlowfishEcbCipher.DecryptPadded(ciphertext, key));
    }
}
