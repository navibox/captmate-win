namespace CaptMate.Core.S57;

/// <summary>
/// Converts the Web-Mercator viewport scale into an approximate physical chart
/// scale denominator for SCAMIN filtering. The input is projected metres per WPF
/// device-independent pixel; latitude corrects Web-Mercator's local scale factor.
/// </summary>
public static class S52DisplayScaleCalculator
{
    private const double DipMillimetres = 25.4 / 96.0;
    private const double MaximumWebMercatorLatitude = 85.0511287798066;

    public static long CalculateDisplayScaleDenominator(
        double projectedMetresPerDip,
        double centreLatitudeDegrees)
    {
        if (!double.IsFinite(projectedMetresPerDip) || projectedMetresPerDip <= 0)
            throw new ArgumentOutOfRangeException(nameof(projectedMetresPerDip));
        if (!double.IsFinite(centreLatitudeDegrees) ||
            Math.Abs(centreLatitudeDegrees) > MaximumWebMercatorLatitude)
            throw new ArgumentOutOfRangeException(nameof(centreLatitudeDegrees));

        var groundMetresPerDip = projectedMetresPerDip *
            Math.Cos(centreLatitudeDegrees * Math.PI / 180.0);
        var denominator = groundMetresPerDip / (DipMillimetres / 1000.0);
        if (!double.IsFinite(denominator) || denominator > long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(projectedMetresPerDip));
        return Math.Max(1, (long)Math.Round(denominator, MidpointRounding.AwayFromZero));
    }
}
