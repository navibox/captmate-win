using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CaptMate.Core.S57;

/// <summary>Implements S-63 cell-key extraction and Blowfish/ZIP cell decryption.</summary>
public sealed class S63CellDecryptor : IS63CellDecryptor
{
    public const long MaximumEncryptedCellBytes = 256L * 1024 * 1024;
    public const long MaximumDecompressedCellBytes = 512L * 1024 * 1024;
    public Stream Decrypt(Stream encryptedCell, S63Permit permit, string hardwareId)
    {
        ArgumentNullException.ThrowIfNull(encryptedCell);
        ArgumentNullException.ThrowIfNull(permit);
        if (encryptedCell.CanSeek && encryptedCell.Length > MaximumEncryptedCellBytes)
            throw new InvalidDataException($"Encrypted S-63 cell exceeds the {MaximumEncryptedCellBytes} byte safety limit.");
        if (permit.EncryptedCellKey1 is null || permit.EncryptedCellKey2 is null ||
            permit.EncryptedChecksum is null)
            throw new InvalidDataException("The S-63 permit does not contain encrypted cell keys and checksum.");

        var hwId = ParseHardwareId(hardwareId);
        var hwId6 = new byte[hwId.Length + 1];
        hwId.CopyTo(hwId6, 0);
        hwId6[^1] = hwId[0];

        if (!ValidateChecksum(permit, hwId6))
            throw new InvalidDataException("S-63 cell permit checksum is invalid for this hardware ID.");

        var key1 = DecryptCellKey(permit.EncryptedCellKey1, hwId6);
        var key2 = DecryptCellKey(permit.EncryptedCellKey2, hwId6);
        using var encryptedBuffer = new MemoryStream();
        var encryptedChunk = new byte[64 * 1024];
        while (true)
        {
            var read = encryptedCell.Read(encryptedChunk, 0, encryptedChunk.Length);
            if (read == 0) break;
            if (encryptedBuffer.Length + read > MaximumEncryptedCellBytes)
                throw new InvalidDataException($"Encrypted S-63 cell exceeds the {MaximumEncryptedCellBytes} byte safety limit.");
            encryptedBuffer.Write(encryptedChunk, 0, read);
        }
        if (!encryptedBuffer.TryGetBuffer(out var encryptedSegment))
            throw new InvalidOperationException("Unable to access the bounded encrypted-cell buffer.");
        var cipherBytes = encryptedSegment.AsSpan(0, checked((int)encryptedBuffer.Length));

        try { return DecryptAndUnzip(cipherBytes, key1); }
        catch (Exception first) when (first is InvalidDataException or IOException or CryptographicException)
        {
            try { return DecryptAndUnzip(cipherBytes, key2); }
            catch (Exception second) when (second is InvalidDataException or IOException or CryptographicException)
            {
                throw new InvalidDataException(
                    $"Neither S-63 cell key could decrypt and decompress ENC cell '{permit.CellName}'.", second);
            }
        }
    }

    public static byte[] DecryptCellKey(string encryptedCellKey, string hardwareId)
    {
        var hwId = ParseHardwareId(hardwareId);
        var hwId6 = new byte[hwId.Length + 1];
        hwId.CopyTo(hwId6, 0);
        hwId6[^1] = hwId[0];
        return DecryptCellKey(encryptedCellKey, hwId6);
    }

    private static byte[] DecryptCellKey(string encryptedCellKey, byte[] hwId6)
    {
        if (encryptedCellKey.Length != 16 || !encryptedCellKey.All(Uri.IsHexDigit))
            throw new InvalidDataException("Encrypted S-63 cell key must be 16 hexadecimal characters.");
        var key = BlowfishEcbCipher.DecryptPadded(Convert.FromHexString(encryptedCellKey), hwId6);
        if (key.Length != 5)
            throw new InvalidDataException("Decrypted S-63 cell key must contain five bytes.");
        return key;
    }

    public static bool ValidateChecksum(S63Permit permit, string hardwareId)
    {
        var hwId = ParseHardwareId(hardwareId);
        var hwId6 = new byte[hwId.Length + 1];
        hwId.CopyTo(hwId6, 0);
        hwId6[^1] = hwId[0];
        return ValidateChecksum(permit, hwId6);
    }

    private static bool ValidateChecksum(S63Permit permit, byte[] hwId6)
    {
        var prefix = permit.CellName + permit.ExpiryDate +
                     permit.EncryptedCellKey1 + permit.EncryptedCellKey2;
        var crc = Crc32.Compute(Encoding.ASCII.GetBytes(prefix));
        var encryptedChecksum = Convert.FromHexString(permit.EncryptedChecksum!);
        var bigEndian = new byte[4]
        {
            (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc
        };
        var littleEndian = new byte[4]
        {
            (byte)crc, (byte)(crc >> 8), (byte)(crc >> 16), (byte)(crc >> 24)
        };

        var expectedBig = BlowfishEcbCipher.EncryptPadded(bigEndian, hwId6);
        var expectedLittle = BlowfishEcbCipher.EncryptPadded(littleEndian, hwId6);
        return CryptographicOperations.FixedTimeEquals(expectedBig, encryptedChecksum) ||
               CryptographicOperations.FixedTimeEquals(expectedLittle, encryptedChecksum);
    }

    private static Stream DecryptAndUnzip(ReadOnlySpan<byte> encrypted, byte[] cellKey)
    {
        var rawBytes = BlowfishEcbCipher.DecryptBlocks(encrypted, cellKey);
        try { return Unzip(rawBytes); }
        catch (Exception rawError) when (rawError is InvalidDataException or IOException)
        {
            try { return Unzip(BlowfishEcbCipher.DecryptPadded(encrypted, cellKey)); }
            catch (Exception paddedError) when (paddedError is InvalidDataException or IOException)
            {
                throw new InvalidDataException("Decrypted S-63 payload is not a valid ZIP archive.", paddedError);
            }
        }
    }

    internal static Stream Unzip(byte[] zipBytes, long maximumDecompressedBytes = MaximumDecompressedCellBytes)
    {
        if (maximumDecompressedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumDecompressedBytes));
        using var archiveStream = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read);
        var entry = archive.Entries.FirstOrDefault(item => !string.IsNullOrEmpty(item.Name))
            ?? throw new InvalidDataException("Decrypted S-63 ZIP archive contains no ENC file.");
        if (entry.Length > maximumDecompressedBytes)
            throw new InvalidDataException($"Decompressed S-63 ENC cell exceeds the {maximumDecompressedBytes} byte safety limit.");

        using var entryStream = entry.Open();
        var output = new MemoryStream((int)Math.Min(entry.Length, 4L * 1024 * 1024));
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = entryStream.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            total += read;
            if (total > maximumDecompressedBytes)
                throw new InvalidDataException($"Decompressed S-63 ENC cell exceeds the {maximumDecompressedBytes} byte safety limit.");
            output.Write(buffer, 0, read);
        }
        output.Position = 0;
        return output;
    }

    private static byte[] ParseHardwareId(string hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId) || hardwareId.Length != 10 ||
            !hardwareId.All(Uri.IsHexDigit))
            throw new InvalidDataException("S-63 hardware ID must be a ten-character hexadecimal representation of five bytes.");
        var bytes = Convert.FromHexString(hardwareId);
        if (bytes.Any(value => !Uri.IsHexDigit((char)value)))
            throw new InvalidDataException("S-63 HW_ID must be five ASCII hexadecimal characters.");
        return bytes;
    }

    private static class Crc32
    {
        public static uint Compute(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in data)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return ~crc;
        }
    }
}
