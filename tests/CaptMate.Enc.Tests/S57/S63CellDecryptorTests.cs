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
    public void RejectsZipEntriesAboveConfiguredDecompressionLimit()
    {
        using var zipBuffer = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(
                   zipBuffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("cell.000");
            using var entryStream = entry.Open();
            entryStream.Write(new byte[64]);
        }

        Assert.Throws<InvalidDataException>(() =>
            S63CellDecryptor.Unzip(zipBuffer.ToArray(), maximumDecompressedBytes: 32));
    }

    [Fact]
    public void RejectsOversizedEncryptedCellBeforeReadingPermitKeys()
    {
        using var stream = new OversizedLengthStream(S63CellDecryptor.MaximumEncryptedCellBytes + 1);
        var permit = new S63Permit("US123456", "20261231");
        var exception = Assert.Throws<InvalidDataException>(() =>
            new S63CellDecryptor().Decrypt(stream, permit, "0123456789"));
        Assert.Contains("safety limit", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class OversizedLengthStream(long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) =>
            throw new InvalidOperationException("Oversized stream should be rejected before reading.");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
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
