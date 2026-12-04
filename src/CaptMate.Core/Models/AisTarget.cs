namespace CaptMate.Core.Models;

public sealed record AisTarget
{
    public required uint Mmsi { get; init; }
    public string? Name { get; init; }
    public string? CallSign { get; init; }
    public string? Destination { get; init; }
    public int? ShipType { get; init; }
    public int? NavigationStatus { get; init; }
    public DataValue<double>? LatitudeDegrees { get; init; }
    public DataValue<double>? LongitudeDegrees { get; init; }
    public DataValue<double>? CourseOverGroundDegrees { get; init; }
    public DataValue<double>? SpeedOverGroundKnots { get; init; }
    public DataValue<double>? HeadingDegrees { get; init; }
    public DateTimeOffset LastReceivedAt { get; init; }

    public bool HasUsablePosition =>
        LatitudeDegrees?.IsUsable == true &&
        LongitudeDegrees?.IsUsable == true &&
        LatitudeDegrees.Value.Value is >= -90 and <= 90 &&
        LongitudeDegrees.Value.Value is >= -180 and <= 180;
}
