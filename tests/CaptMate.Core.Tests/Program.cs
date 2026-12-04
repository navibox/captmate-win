using CaptMate.Core.Geo;
using CaptMate.Core.Models;

var tests = new (string Name, Action Run)[]
{
    ("Bearing normalization", () =>
    {
        AssertNear(350, NavigationMath.NormalizeBearing(-10), 1e-9);
        AssertNear(0, NavigationMath.NormalizeBearing(720), 1e-9);
    }),
    ("Nautical mile distance", () =>
    {
        var start = new GeoPosition(0, 0);
        var oneNauticalMileEast = new GeoPosition(0, 1.0 / 60.0);
        AssertNear(1, NavigationMath.DistanceNauticalMiles(start, oneNauticalMileEast), 0.002);
    }),
    ("Initial bearing", () =>
    {
        AssertNear(90, NavigationMath.InitialBearingDegrees(
            new GeoPosition(0, 0), new GeoPosition(0, 1)), 1e-9);
        AssertNear(0, NavigationMath.InitialBearingDegrees(
            new GeoPosition(0, 0), new GeoPosition(1, 0)), 1e-9);
    }),
    ("Speed conversions", () =>
    {
        AssertNear(1, NavigationMath.KnotsToMetersPerSecond(1.943844492), 1e-6);
        AssertNear(10, NavigationMath.KilometersPerHourToKnots(18.52), 1e-9);
    }),
    ("Coordinate validation", () =>
    {
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new GeoPosition(91, 0));
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new GeoPosition(0, 181));
    }),
    ("Data freshness and quality", () =>
    {
        var received = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var value = new DataValue<double>(12.5, received, "test-source");
        Assert(value.IsUsable, "Valid data should be usable.");
        Assert(value.IsStale(received.AddMinutes(2), TimeSpan.FromMinutes(1)),
            "Old data should be stale.");
        var invalid = value with { Quality = DataQuality.Invalid };
        Assert(!invalid.IsUsable, "Invalid data must not be usable.");
    }),
    ("Vessel position availability", () =>
    {
        var state = new VesselState
        {
            LatitudeDegrees = new DataValue<double>(25, DateTimeOffset.UtcNow, "gps"),
            LongitudeDegrees = new DataValue<double>(55, DateTimeOffset.UtcNow, "gps")
        };
        Assert(state.HasUsablePosition, "Valid GPS coordinates should be available.");
    })
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS  {test.Name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.WriteLine($"FAIL  {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"\n{tests.Length - failures}/{tests.Length} checks passed.");
return failures == 0 ? 0 : 1;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertNear(double expected, double actual, double tolerance)
{
    if (Math.Abs(expected - actual) > tolerance)
        throw new InvalidOperationException($"Expected {expected}, got {actual} (tolerance {tolerance}).");
}

static void AssertThrows<TException>(Action action) where TException : Exception
{
    try { action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}
