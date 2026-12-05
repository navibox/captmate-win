using CaptMate.Core.S57;

namespace CaptMate.Enc.Tests.S57;

public sealed class S52DepthPortrayalTests
{
    private static FeatureObject DepthArea(string minimum, string maximum)
    {
        var feature = new FeatureObject(new FeatureRecordIdentifier(100, 1, 3, 1,
            S52Portrayal.DepthArea, 1, 1));
        feature.AddAttributes([
            new S57Attribute(S52Portrayal.DepthRangeMinimumAttribute, minimum, "ATTF", ReadOnlyMemory<byte>.Empty),
            new S57Attribute(S52Portrayal.DepthRangeMaximumAttribute, maximum, "ATTF", ReadOnlyMemory<byte>.Empty)
        ]);
        return feature;
    }

    [Theory]
    [InlineData("0", "1.9", S52DepthBand.VeryShallow)]
    [InlineData("1.9", "4.9", S52DepthBand.Shallow)]
    [InlineData("4.9", "6.0", S52DepthBand.SafetyBand)]
    [InlineData("5.0", "12.0", S52DepthBand.Deep)]
    public void DepthAreasAreClassifiedAgainstConfiguredSafetyDepth(
        string minimum, string maximum, S52DepthBand expected)
    {
        var actual = S52Portrayal.ClassifyDepthArea(DepthArea(minimum, maximum));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("-2.0", "-0.1", S52DepthBand.VeryShallow)]
    [InlineData("-2.0", "1.0", S52DepthBand.VeryShallow)]
    [InlineData("-1.0", "4.0", S52DepthBand.Shallow)]
    [InlineData("-1.0", "6.0", S52DepthBand.SafetyBand)]
    public void SignedDepthValuesIncludingDryingHeightsAreAccepted(
        string minimum, string maximum, S52DepthBand expected)
    {
        Assert.Equal(expected, S52Portrayal.ClassifyDepthArea(DepthArea(minimum, maximum)));
    }

    [Fact]
    public void DepthAreaStyleUsesPaletteSpecificDepthBandColour()
    {
        var feature = DepthArea("0", "1.5");
        var day = S52Portrayal.Resolve(feature, S52ColorScheme.Day);
        var night = S52Portrayal.Resolve(feature, S52ColorScheme.Night);

        Assert.Equal(S52DepthBand.VeryShallow, day.DepthBand);
        Assert.NotEqual(day.FillArgb, night.FillArgb);
    }

    [Fact]
    public void MissingMalformedDuplicateOrReversedDepthRangesRemainUnknown()
    {
        var missing = new FeatureObject(new FeatureRecordIdentifier(100, 2, 3, 1,
            S52Portrayal.DepthArea, 1, 1));
        Assert.Equal(S52DepthBand.Unknown, S52Portrayal.ClassifyDepthArea(missing));

        var malformed = DepthArea("not-a-depth", "10");
        Assert.Equal(S52DepthBand.Unknown, S52Portrayal.ClassifyDepthArea(malformed));

        var reversed = DepthArea("10", "2");
        Assert.Equal(S52DepthBand.Unknown, S52Portrayal.ClassifyDepthArea(reversed));

        var duplicate = DepthArea("1", "4");
        duplicate.AddAttributes([
            new S57Attribute(S52Portrayal.DepthRangeMinimumAttribute, "2", "ATTF", ReadOnlyMemory<byte>.Empty)
        ]);
        Assert.Equal(S52DepthBand.Unknown, S52Portrayal.ClassifyDepthArea(duplicate));
    }

    [Fact]
    public void SafetyContourIsEmphasizedOnlyWhenItsValueMatchesConfiguredDepth()
    {
        var feature = new FeatureObject(new FeatureRecordIdentifier(100, 3, 2, 1,
            S52Portrayal.DepthContour, 1, 1));
        feature.AddAttributes([
            new S57Attribute(S52Portrayal.DepthContourValueAttribute, "5.0", "ATTF", ReadOnlyMemory<byte>.Empty)
        ]);

        var emphasized = S52Portrayal.Resolve(feature);
        var ordinary = S52Portrayal.Resolve(feature, settings: new S52DisplaySettings(10, 2));

        Assert.Equal(2.2, emphasized.LineWidth);
        Assert.True(emphasized.DisplayPriority > ordinary.DisplayPriority);
        Assert.NotEqual(emphasized.LineArgb, ordinary.LineArgb);
    }

    [Fact]
    public void DisplaySettingsRejectUnsafeOrNonFiniteThresholds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new S52DisplaySettings(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new S52DisplaySettings(double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new S52DisplaySettings(2, 2));
    }
}