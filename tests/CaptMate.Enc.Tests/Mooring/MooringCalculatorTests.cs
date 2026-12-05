using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly VesselGeometry Vessel = new(12, 4, 0, 0);

    [Fact]
    public void CalculatesDistanceToNorthSouthBerthFace()
    {
        // Berth runs north/south at longitude 0.001; vessel is west of it.
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now);

        Assert.InRange(result.DistanceToBerthMetres, 110, 112);
        Assert.InRange(result.HullClearanceToBerthMetres, 104, 106);
        Assert.Equal(MooringAlertLevel.Normal, result.AlertLevel);
        Assert.Null(result.EstimatedContactSeconds);
    }

    [Fact]
    public void ComputesPositiveClosingSpeedWhenMovingTowardBerth()
    {
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 1, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now);

        Assert.InRange(result.ClosingSpeedKnots, 0.99, 1.01);
        Assert.NotNull(result.EstimatedContactSeconds);
        Assert.True(result.EstimatedContactSeconds.Value > 200);
    }


    [Fact]
    public void FiniteBerthEndDoesNotExtendTheBerthFaceToInfinity()
    {
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Short pier", new GeoPosition(0.001, 0.001), new GeoPosition(0.002, 0.001)),
            Now);

        // The nearest berth endpoint is north of the vessel. Clearance must
        // include the longitudinal gap, not use the infinite-line distance.
        Assert.True(result.HullClearanceToBerthMetres > 140,
            $"Expected endpoint-aware clearance > 140 m, got {result.HullClearanceToBerthMetres:0.0} m.");
    }

    [Fact]
    public void DetectsBerthSegmentIntersectingTheVesselFootprint()
    {
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Pier end", new GeoPosition(0.00001, 0.00002), new GeoPosition(0.00008, 0.00002)),
            Now);

        Assert.Equal(0, result.HullClearanceToBerthMetres, precision: 6);
        Assert.Equal(MooringAlertLevel.Critical, result.AlertLevel);
    }

    [Fact]
    public void RejectsStaleGnssFix()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now.AddSeconds(-10), 90, 0, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now));
        Assert.Contains("stale", ex.Message);
    }

    [Fact]
    public void RejectsInvalidBerthCoordinates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Bad", new GeoPosition(91, 0), new GeoPosition(0, 1)),
            Now));
    }

    [Fact]
    public void RejectsNonFiniteMooringSafetyLimits()
    {
        var observation = new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90);
        var berth = new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001));

        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            observation, Vessel, berth, Now,
            MooringLimits.Default with { CautionDistanceMetres = double.NaN }));
        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            observation, Vessel, berth, Now,
            MooringLimits.Default with { WarningDistanceMetres = double.PositiveInfinity }));
        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            observation, Vessel, berth, Now,
            MooringLimits.Default with { CriticalDistanceMetres = double.NegativeInfinity }));
        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            observation, Vessel, berth, Now,
            MooringLimits.Default with { MaximumClosingSpeedKnots = double.NaN }));
        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            observation, Vessel, berth, Now,
            MooringLimits.Default with { MaximumLateralSpeedKnots = double.PositiveInfinity }));
    }

    [Fact]
    public void RejectsMissingHeadingInsteadOfInventingMotion()
    {
        Assert.Throws<InvalidOperationException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, null, 0, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now));
    }
}
