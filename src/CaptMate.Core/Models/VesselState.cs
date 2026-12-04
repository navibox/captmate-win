namespace CaptMate.Core.Models;

public sealed record VesselState
{
    public DataValue<double>? LatitudeDegrees { get; init; }
    public DataValue<double>? LongitudeDegrees { get; init; }
    public DataValue<double>? HeadingTrueDegrees { get; init; }
    public DataValue<double>? CourseOverGroundDegrees { get; init; }
    public DataValue<double>? SpeedOverGroundKnots { get; init; }
    public DataValue<double>? RateOfTurnDegreesPerMinute { get; init; }
    public DataValue<double>? SpeedThroughWaterKnots { get; init; }

    public bool HasUsablePosition =>
        LatitudeDegrees?.IsUsable == true &&
        LongitudeDegrees?.IsUsable == true &&
        LatitudeDegrees.Value.Value is >= -90 and <= 90 &&
        LongitudeDegrees.Value.Value is >= -180 and <= 180;
}
