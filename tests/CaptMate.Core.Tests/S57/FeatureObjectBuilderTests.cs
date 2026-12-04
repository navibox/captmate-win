using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class FeatureObjectBuilderTests
{
    [Fact]
    public void WithFoid_RejectsConflictingIdentifiers()
    {
        var builder = new FeatureObjectBuilder()
            .WithFrid(new FeatureRecordIdentifier(100, 1, 1, 1, 1, 1, 1))
            .WithFoid(new FeatureObjectIdentifier(540, 123, 0));
        Assert.Throws<InvalidOperationException>(() =>
            builder.WithFoid(new FeatureObjectIdentifier(540, 124, 0)));
    }
}
