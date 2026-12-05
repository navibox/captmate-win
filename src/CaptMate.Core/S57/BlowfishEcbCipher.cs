using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace CaptMate.Core.S57;

/// <summary>Blowfish ECB block processing with the RFC 1423/PKCS#5 eight-byte padding used by S-63.</summary>
public static class BlowfishEcbCipher
{
    public const int BlockSize = 8;

    public static byte[] EncryptPadded(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key)
    {
        ValidateKey(key);
        var padding = BlockSize - plaintext.Length % BlockSize;
        var input = new byte[plaintext.Length + padding];
        plaintext.CopyTo(input);
        input.AsSpan(plaintext.Length).Fill((byte)padding);
        return Transform(input, key, encrypt: true);
    }

    public static byte[] DecryptBlocks(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> key)
    {
        ValidateKey(key);
        if (ciphertext.IsEmpty || ciphertext.Length % BlockSize != 0)
            throw new InvalidDataException("S-63 Blowfish ciphertext must contain complete eight-byte blocks.");
        return Transform(ciphertext.ToArray(), key, encrypt: false);
    }

    public static byte[] DecryptPadded(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> key)
    {
        ValidateKey(key);
        if (ciphertext.IsEmpty || ciphertext.Length % BlockSize != 0)
            throw new InvalidDataException("S-63 Blowfish ciphertext must contain complete eight-byte blocks.");

        var padded = DecryptBlocks(ciphertext, key);
        var padding = padded[^1];
        if (padding is < 1 or > BlockSize || padding > padded.Length)
            throw new InvalidDataException("S-63 Blowfish padding is invalid.");
        for (var i = padded.Length - padding; i < padded.Length; i++)
        {
            if (padded[i] != padding)
                throw new InvalidDataException("S-63 Blowfish padding is invalid.");
        }
        return padded[..^padding];
    }

    public static byte[] EncryptBlock(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key)
    {
        if (plaintext.Length != BlockSize) throw new ArgumentException("Blowfish block must be eight bytes.", nameof(plaintext));
        ValidateKey(key);
        return Transform(plaintext.ToArray(), key, encrypt: true);
    }

    public static byte[] DecryptBlock(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> key)
    {
        if (ciphertext.Length != BlockSize) throw new ArgumentException("Blowfish block must be eight bytes.", nameof(ciphertext));
        ValidateKey(key);
        return Transform(ciphertext.ToArray(), key, encrypt: false);
    }

    private static byte[] Transform(byte[] input, ReadOnlySpan<byte> key, bool encrypt)
    {
        var engine = new BlowfishEngine();
        engine.Init(encrypt, new KeyParameter(key.ToArray()));
        // BlowfishEngine reads each complete block into local words before writing it,
        // so input/output may safely be the same array. This avoids another full-cell
        // allocation for large S-63 payloads.
        for (var offset = 0; offset < input.Length; offset += BlockSize)
            engine.ProcessBlock(input, offset, input, offset);
        return input;
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length is < 4 or > 56)
            throw new ArgumentOutOfRangeException(nameof(key), "Blowfish keys must contain between 4 and 56 bytes.");
    }
}
