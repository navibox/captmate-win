using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class AttributeFieldDecoderTests
{
    [Fact]
    public void DecodeAttf_ReadsMultipleAttributesAndPreservesSourceTag()
    {
        byte[] field = [0x00, 0x01, (byte)'A', (byte)'B', 0x1F, 0x00, 0x02, (byte)'C', 0x1E];

        var attributes = AttributeFieldDecoder.DecodeAttf(field);

        Assert.Collection(attributes,
            first =>
            {
                Assert.Equal((ushort)1, first.Code);
                Assert.Equal("AB", first.Value);
                Assert.Equal("ATTF", first.SourceTag);
            },
            second =>
            {
                Assert.Equal((ushort)2, second.Code);
                Assert.Equal("C", second.Value);
            });
    }

    [Fact]
    public void DecodeNatf_UsesNatfSourceTag()
    {
        byte[] field = [0x00, 0x17, (byte)'N', (byte)'a', (byte)'m', (byte)'e', 0x1E];

        var attribute = Assert.Single(AttributeFieldDecoder.DecodeNatf(field));

        Assert.Equal("NATF", attribute.SourceTag);
        Assert.Equal("Name", attribute.Value);
    }

    [Fact]
    public void Decode_RejectsTruncatedAttributeCode()
    {
        Assert.Throws<InvalidDataException>(() => AttributeFieldDecoder.DecodeAttf([0x01]));
    }

    [Fact]
    public void FeatureBuilder_CombinesIdentifiersAndBothAttributeTypes()
    {
        var frid = new FeatureRecordIdentifier(100, 42, 1, 2, 3, 1, 1);
        var foid = new FeatureObjectIdentifier(540, 1234, 0);
        var builder = new FeatureObjectBuilder()
            .WithFrid(frid)
            .WithFoid(foid)
            .AddAttf([0x00, 0x01, (byte)'V', 0x1E])
            .AddNatf([0x00, 0x02, (byte)'N', 0x1E]);

        var feature = builder.Build();

        Assert.Equal(frid, feature.Frid);
        Assert.Equal(foid, feature.Foid);
        Assert.Collection(feature.Attributes, _ => { }, _ => { });
        Assert.Equal("V", Assert.Single(feature.FindAttributes(1)).Value);
    }

    [Fact]
    public void FeatureObject_RejectsConflictingFoid()
    {
        var feature = new FeatureObject(
            new FeatureRecordIdentifier(100, 1, 1, 1, 1, 1, 1),
            new FeatureObjectIdentifier(1, 2, 0));

        Assert.Throws<InvalidOperationException>(() =>
            feature.SetFoid(new FeatureObjectIdentifier(1, 3, 0)));
    }
}
