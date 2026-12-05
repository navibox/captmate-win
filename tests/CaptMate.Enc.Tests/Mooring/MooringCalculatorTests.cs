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

    [Theory]
    [InlineData(double.NaN, 10, 3, 1, 0.5)]
    [InlineData(double.PositiveInfinity, 10, 3, 1, 0.5)]
    [InlineData(30, 5, 3, double.NaN, 0.5)]
    [InlineData(30, 10, 15, 1, 0.5)]
    public void RejectsInvalidMooringThresholds(
        double caution, double warning, double critical,
        double maximumClosing, double maximumLateral)
    {
        var limits = new MooringLimits(TimeSpan.FromSeconds(3),
            caution, warning, critical, maximumClosing, maximumLateral);

        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now, limits));
    }

    [Fact]
    public void CalculatesBerthClearanceAcrossTheAntimeridian()
    {
        // The vessel is just west of 180°E; the berth is just east of 180°W.
        // The shortest longitude delta is about 222 m, not nearly a full globe.
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 179.999), Now, 90, 0, 90),
            Vessel,
            new BerthFace("Dateline berth",
                new GeoPosition(-0.001, -179.999),
                new GeoPosition(0.001, -179.999)),
            Now);

        Assert.InRange(result.DistanceToBerthMetres, 220, 224);
        Assert.InRange(result.HullClearanceToBerthMetres, 214, 218);
        Assert.InRange(result.VesselCentrePosition.Longitude, 179.998, 180);
    }

    [Fact]
    public void ProjectsOntoNearestPolylineSegmentAndUsesCumulativeChainage()
    {
        var berth = BerthFace.FromPoints("L-shaped berth", new[]
        {
            new GeoPosition(0.001, 0.001),
            new GeoPosition(0, 0.001),
            new GeoPosition(0, 0.002)
        });

        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(-0.0005, 0.0015), Now, 90, 0, 90),
            Vessel, berth, Now);

        Assert.InRange(result.DistanceToBerthMetres, 54, 57);
        Assert.InRange(result.AlongBerthPositionMetres, 165, 168);
        Assert.InRange(result.HullClearanceToBerthMetres, 53, 55);
    }

    [Fact]
    public void PolylineClearanceChecksEveryFiniteSegmentAndHullCorner()
    {
        var berth = BerthFace.FromPoints("Corner berth", new[]
        {
            new GeoPosition(0.0002, 0.0002),
            new GeoPosition(0, 0.0002),
            new GeoPosition(0, 0.0004)
        });

        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel, berth, Now);

        Assert.True(result.HullClearanceToBerthMetres >= 0);
        Assert.True(double.IsFinite(result.HullClearanceToBerthMetres));
    }

    [Fact]
    public void RejectsDuplicateAdjacentPolylineVertices()
    {
        var berth = BerthFace.FromPoints("Invalid berth", new[]
        {
            new GeoPosition(0, 0.001),
            new GeoPosition(0, 0.001),
            new GeoPosition(0.001, 0.001)
        });

        Assert.Throws<ArgumentException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel, berth, Now));
    }

    [Fact]
    public void LegacyStraightBerthConstructorRemainsSupported()
    {
        var legacy = new BerthFace("Legacy", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001));
        var result = MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, 90, 0, 90),
            Vessel, legacy, Now);

        Assert.InRange(result.DistanceToBerthMetres, 110, 112);
        Assert.InRange(result.HullClearanceToBerthMetres, 104, 106);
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
    public void RejectsMissingHeadingInsteadOfInventingMotion()
    {
        Assert.Throws<InvalidOperationException>(() => MooringCalculator.Calculate(
            new MooringObservation(new GeoPosition(0, 0), Now, null, 0, 90),
            Vessel,
            new BerthFace("Test", new GeoPosition(-0.001, 0.001), new GeoPosition(0.001, 0.001)),
            Now));
    }
}
