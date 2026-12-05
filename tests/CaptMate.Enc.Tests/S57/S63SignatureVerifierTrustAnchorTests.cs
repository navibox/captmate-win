using System.Security.Cryptography;
using CaptMate.Core.S57;

namespace CaptMate.Enc.Tests.S57;

public sealed class S63SignatureVerifierTrustAnchorTests
{
    [Fact]
    public void Constructor_RejectsCertificateWithoutMatchingIndependentFingerprint()
    {
        var certificate = new byte[] { 1, 2, 3, 4 };
        var wrongFingerprint = Convert.ToHexString(SHA256.HashData(new byte[] { 9, 8, 7, 6 }));

        Assert.Throws<InvalidDataException>(() =>
            new S63SignatureVerifier(certificate, wrongFingerprint));
    }

    [Fact]
    public void Constructor_AcceptsOnlyExactSha256Fingerprint()
    {
        var certificate = new byte[] { 1, 2, 3, 4 };
        var fingerprint = Convert.ToHexString(SHA256.HashData(certificate));

        var verifier = new S63SignatureVerifier(certificate, fingerprint);

        Assert.Equal(fingerprint, verifier.IhoCertificateSha256);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-fingerprint")]
    [InlineData("AABB")]
    public void Constructor_RejectsMalformedFingerprint(string fingerprint)
    {
        Assert.Throws<ArgumentException>(() =>
            new S63SignatureVerifier(new byte[] { 1, 2, 3 }, fingerprint));
    }
}
