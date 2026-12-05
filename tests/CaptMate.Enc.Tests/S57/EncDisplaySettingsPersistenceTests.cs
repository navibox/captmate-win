using CaptMate.Core.Charts;

namespace CaptMate.Enc.Tests.S57;

public sealed class EncDisplaySettingsPersistenceTests
{
    [Fact]
    public void DefaultSafetyDepthIsValidAndStable()
    {
        var settings = new ChartUserSettings();
        Assert.Equal(5.0, settings.S52SafetyDepthMeters);
        Assert.DoesNotContain(settings.Validate(), error => error.Contains("safety depth", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidSafetyDepthIsRejected(double depth)
    {
        var settings = new ChartUserSettings { S52SafetyDepthMeters = depth };
        Assert.Contains(settings.Validate(), error => error.Contains("safety depth", StringComparison.OrdinalIgnoreCase));
    }
}
