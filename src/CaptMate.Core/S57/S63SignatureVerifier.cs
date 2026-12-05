using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.X509;

namespace CaptMate.Core.S57;

/// <summary>
/// Verifies the two-level S-63 signature chain using an independently installed IHO.CRT.
/// The certificate is supplied by the operator; no trust anchor is downloaded or bundled.
/// </summary>
public sealed class S63SignatureVerifier : IS63SignatureVerifier
{
    public const int MaximumSignatureFileBytes = 64 * 1024;
    public const long MaximumEncryptedCellBytes = 256L * 1024 * 1024;

    private readonly byte[] _ihoCertificateBytes;

    /// <summary>
    /// Installs an IHO certificate only when its SHA-256 fingerprint matches
    /// a value independently obtained from the IHO Scheme Administrator.
    /// A certificate file supplied alongside an exchange set is not trusted
    /// merely because it can verify that exchange set's server signature.
    /// </summary>
    public S63SignatureVerifier(byte[] ihoCertificateBytes, string expectedIhoCertificateSha256)
    {
        ArgumentNullException.ThrowIfNull(ihoCertificateBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedIhoCertificateSha256);
        if (ihoCertificateBytes.Length == 0)
            throw new ArgumentException("IHO certificate bytes cannot be empty.", nameof(ihoCertificateBytes));

        var normalizedFingerprint = expectedIhoCertificateSha256
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (normalizedFingerprint.Length != 64 ||
            !normalizedFingerprint.All(Uri.IsHexDigit))
            throw new ArgumentException(
                "Expected IHO certificate SHA-256 fingerprint must contain exactly 64 hexadecimal characters.",
                nameof(expectedIhoCertificateSha256));

        var expected = Convert.FromHexString(normalizedFingerprint);
        var actual = SHA256.HashData(ihoCertificateBytes);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            throw new InvalidDataException(
                "Installed IHO certificate fingerprint does not match the independently trusted SHA-256 fingerprint.");

        _ihoCertificateBytes = ihoCertificateBytes.ToArray();
        IhoCertificateSha256 = Convert.ToHexString(actual);
    }

    public string IhoCertificateSha256 { get; }

    public void Verify(Stream encryptedCell, Stream signatureFile, string cellName)
    {
        ArgumentNullException.ThrowIfNull(encryptedCell);
        ArgumentNullException.ThrowIfNull(signatureFile);
        if (string.IsNullOrWhiteSpace(cellName))
            throw new ArgumentException("Cell name is required.", nameof(cellName));

        using var signatureBuffer = new MemoryStream();
        var signatureChunk = new byte[4096];
        while (true)
        {
            var read = signatureFile.Read(signatureChunk, 0, signatureChunk.Length);
            if (read == 0) break;
            if (signatureBuffer.Length + read > MaximumSignatureFileBytes)
                throw new InvalidDataException($"S-63 signature file exceeds the {MaximumSignatureFileBytes} byte safety limit.");
            signatureBuffer.Write(signatureChunk, 0, read);
        }
        var signatureBytes = signatureBuffer.ToArray();
        var signatureText = Encoding.ASCII.GetString(signatureBytes);
        var elements = ParseElements(signatureText);
        if (elements.Count != 8 ||
            elements[0].Name != "Signature part R" ||
            elements[1].Name != "Signature part S" ||
            elements[2].Name != "Signature part R" ||
            elements[3].Name != "Signature part S" ||
            elements[4].Name != "BIG p" ||
            elements[5].Name != "BIG q" ||
            elements[6].Name != "BIG g" ||
            elements[7].Name != "BIG y")
            throw new InvalidDataException("S-63 signature file has an invalid element order.");

        var publicKeyStart = signatureText.IndexOf("// BIG p", StringComparison.Ordinal);
        if (publicKeyStart < 0)
            throw new InvalidDataException("S-63 signature file does not contain a data server public key.");
        var publicKeyFile = Encoding.ASCII.GetBytes(signatureText[publicKeyStart..]);

        var firstSignature = CreateSignature(elements[0].HexValue, elements[1].HexValue);
        var certificateSignature = CreateSignature(elements[2].HexValue, elements[3].HexValue);
        var serverPublicKey = new DsaPublicKeyParameters(
            new BigInteger(1, Convert.FromHexString(elements[7].HexValue)),
            new DsaParameters(
                new BigInteger(1, Convert.FromHexString(elements[4].HexValue)),
                new BigInteger(1, Convert.FromHexString(elements[5].HexValue)),
                new BigInteger(1, Convert.FromHexString(elements[6].HexValue))));

        using var certificateStream = new MemoryStream(_ihoCertificateBytes, writable: false);
        var certificate = new X509CertificateParser().ReadCertificate(certificateStream);
        certificate.CheckValidity(DateTime.UtcNow);
        if (certificate.GetPublicKey() is not DsaPublicKeyParameters ihoPublicKey)
            throw new InvalidDataException("Installed IHO certificate does not contain a DSA public key.");

        var certificateHash = SHA1.HashData(publicKeyFile);
        if (!VerifyDsa(ihoPublicKey, certificateHash, certificateSignature))
            throw new InvalidDataException("S-63 data server certificate is not authenticated by the installed IHO certificate.");

        if (!encryptedCell.CanSeek)
            throw new InvalidDataException("S-63 signature verification requires a seekable encrypted cell stream.");
        if (encryptedCell.Length > MaximumEncryptedCellBytes)
            throw new InvalidDataException($"Encrypted S-63 cell exceeds the {MaximumEncryptedCellBytes} byte safety limit.");
        encryptedCell.Position = 0;
        var cellHash = SHA1.HashData(encryptedCell);
        encryptedCell.Position = 0;
        if (!VerifyDsa(serverPublicKey, cellHash, firstSignature))
            throw new InvalidDataException($"S-63 signature verification failed for ENC cell '{cellName}'.");
    }

    private static IReadOnlyList<SignatureElement> ParseElements(string text)
    {
        var matches = Regex.Matches(text,
            @"(?ms)^//\s*(?<name>[^\r\n]+)\r?\n(?<data>.*?\.)");
        var result = new List<SignatureElement>(matches.Count);
        foreach (Match match in matches)
        {
            var name = match.Groups["name"].Value.Trim().TrimEnd(':');
            var hex = Regex.Replace(match.Groups["data"].Value, @"[^0-9A-Fa-f]", string.Empty);
            if (hex.Length == 0 || hex.Length % 2 != 0)
                throw new InvalidDataException($"S-63 signature element '{name}' contains invalid hexadecimal data.");
            result.Add(new SignatureElement(name, hex));
        }
        return result;
    }

    private static (BigInteger R, BigInteger S) CreateSignature(string r, string s)
    {
        if (r.Length != 40 || s.Length != 40)
            throw new InvalidDataException("S-63 DSA signature R and S values must each contain 20 bytes.");
        return (new BigInteger(1, Convert.FromHexString(r)),
            new BigInteger(1, Convert.FromHexString(s)));
    }

    private static bool VerifyDsa(DsaPublicKeyParameters key, byte[] hash,
        (BigInteger R, BigInteger S) signature)
    {
        var verifier = new DsaSigner();
        verifier.Init(false, key);
        return verifier.VerifySignature(hash, signature.R, signature.S);
    }

    private sealed record SignatureElement(string Name, string HexValue);
}
