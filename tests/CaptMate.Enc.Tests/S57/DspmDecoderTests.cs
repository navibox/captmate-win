using System.Buffers.Binary;
using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class DspmDecoderTests
{
    [Fact]
    public void DecodeDspm_ReadsCoordinateAndSoundingMultipliersAtDefinedOffsets()
    {
        var data = new byte[24];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16, 4), 10_000_000);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20, 4), 10);

        var parameters = ChartDisplayParameters.DecodeDspm(data);

        Assert.Equal(10_000_000, parameters.CoordinateMultiplier);
        Assert.Equal(10, parameters.SoundingMultiplier);
    }

    [Fact]
    public void DecodeDspm_RejectsTruncatedField()
    {
        Assert.Throws<InvalidDataException>(() => ChartDisplayParameters.DecodeDspm(new byte[23]));
    }
}
