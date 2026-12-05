using System.Security.Cryptography;
using System.Text;
using CaptMate.Core.S57;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace CaptMate.Enc.Tests.S57;

public sealed class S63SignatureVerifierChainTests
{
    private static readonly Lazy<TestMaterial> Material = new(CreateTestMaterial);

    [Fact]
    public void Verify_AcceptsCellWithValidDataServerAndPinnedIhoSignatures()
    {
        var material = Material.Value;
        using var cell = new MemoryStream(material.CellBytes);
        using var signature = new MemoryStream(material.SignatureBytes);
        var verifier = new S63SignatureVerifier(
            material.IhoCertificateBytes, material.IhoCertificateSha256);

        verifier.Verify(cell, signature, "GB123456");

        Assert.Equal(Convert.ToHexString(SHA256.HashData(material.IhoCertificateBytes)),
            verifier.IhoCertificateSha256);
        Assert.Equal(0, cell.Position);
    }

    [Fact]
    public void Verify_RejectsCellTamperedAfterSigning()
    {
        var material = Material.Value;
        var tampered = material.CellBytes.ToArray();
        tampered[0] ^= 0x40;
        using var cell = new MemoryStream(tampered);
        using var signature = new MemoryStream(material.SignatureBytes);
        var verifier = new S63SignatureVerifier(
            material.IhoCertificateBytes, material.IhoCertificateSha256);

        Assert.Throws<InvalidDataException>(() =>
            verifier.Verify(cell, signature, "GB123456"));
    }

    [Fact]
    public void Verify_RejectsOversizedSignatureFileBeforeParsing()
    {
        var material = Material.Value;
        using var cell = new MemoryStream(material.CellBytes);
        using var signature = new MemoryStream(new byte[S63SignatureVerifier.MaximumSignatureFileBytes + 1]);
        var verifier = new S63SignatureVerifier(
            material.IhoCertificateBytes, material.IhoCertificateSha256);

        var error = Assert.Throws<InvalidDataException>(() =>
            verifier.Verify(cell, signature, "GB123456"));

        Assert.Contains("safety limit", error.Message);
    }

    private static TestMaterial CreateTestMaterial()
    {
        var random = new SecureRandom();
        var parameterGenerator = new DsaParametersGenerator();
        parameterGenerator.Init(1024, 80, random);
        var parameters = parameterGenerator.GenerateParameters();

        var ihoPair = GenerateKeyPair(parameters, random);
        var serverPair = GenerateKeyPair(parameters, random);
        var certificate = CreateCertificate(ihoPair);
        var certificateBytes = certificate.GetEncoded();

        var cellBytes = Encoding.ASCII.GetBytes("Synthetic encrypted ENC cell payload");
        var serverPublic = (DsaPublicKeyParameters)serverPair.Public;
        var publicKeyText = new StringBuilder()
            .Append(Element("BIG p", parameters.P))
            .Append(Element("BIG q", parameters.Q))
            .Append(Element("BIG g", parameters.G))
            .Append(Element("BIG y", serverPublic.Y))
            .ToString();
        var publicKeyBytes = Encoding.ASCII.GetBytes(publicKeyText);
        var certificateSignature = Sign(ihoPair.Private, SHA1.HashData(publicKeyBytes));
        var cellSignature = Sign(serverPair.Private, SHA1.HashData(cellBytes));
        var signatureText = new StringBuilder()
            .Append(Element("Signature part R", cellSignature.R, 20))
            .Append(Element("Signature part S", cellSignature.S, 20))
            .Append(Element("Signature part R", certificateSignature.R, 20))
            .Append(Element("Signature part S", certificateSignature.S, 20))
            .Append(publicKeyText)
            .ToString();

        return new TestMaterial(
            certificateBytes,
            Convert.ToHexString(SHA256.HashData(certificateBytes)),
            cellBytes,
            Encoding.ASCII.GetBytes(signatureText));
    }

    private static AsymmetricCipherKeyPair GenerateKeyPair(
        DsaParameters parameters, SecureRandom random)
    {
        var generator = new DsaKeyPairGenerator();
        generator.Init(new DsaKeyGenerationParameters(random, parameters));
        return generator.GenerateKeyPair();
    }

    private static X509Certificate CreateCertificate(AsymmetricCipherKeyPair pair)
    {
        var generator = new X509V3CertificateGenerator();
        var name = new X509Name("CN=CaptMate Synthetic IHO Test");
        generator.SetSerialNumber(BigInteger.ValueOf(1));
        generator.SetIssuerDN(name);
        generator.SetSubjectDN(name);
        generator.SetNotBefore(DateTime.UtcNow.AddDays(-1));
        generator.SetNotAfter(DateTime.UtcNow.AddDays(1));
        generator.SetPublicKey(pair.Public);
        var signatureFactory = new Asn1SignatureFactory(
            "SHA1WITHDSA", pair.Private, new SecureRandom());
        return generator.Generate(signatureFactory);
    }

    private static (BigInteger R, BigInteger S) Sign(
        AsymmetricKeyParameter privateKey, byte[] hash)
    {
        var signer = new DsaSigner();
        signer.Init(true, privateKey);
        var signature = signer.GenerateSignature(hash);
        return (signature[0], signature[1]);
    }

    private static string Element(string name, BigInteger value)
    {
        var hex = value.ToString(16).ToUpperInvariant();
        if (hex.Length % 2 != 0)
            hex = "0" + hex;
        return $"// {name}\n{hex}.\n";
    }

    private static string Element(string name, BigInteger value, int byteLength)
    {
        var bytes = value.ToByteArrayUnsigned();
        if (bytes.Length > byteLength)
            throw new InvalidOperationException("Synthetic DSA value exceeds the expected length.");
        var padded = new byte[byteLength];
        bytes.CopyTo(padded, byteLength - bytes.Length);
        return $"// {name}\n{Convert.ToHexString(padded)}.\n";
    }

    private sealed record TestMaterial(
        byte[] IhoCertificateBytes,
        string IhoCertificateSha256,
        byte[] CellBytes,
        byte[] SignatureBytes);
}
