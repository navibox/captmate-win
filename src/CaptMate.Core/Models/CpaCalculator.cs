using CaptMate.Core.Geo;

namespace CaptMate.Core.Models;

public sealed record CpaResult(
    bool IsAvailable,
    string? UnavailableReason,
    double? RangeNauticalMiles,
    double? TimeToCpaMinutes,
    double? ClosestPointOfApproachNauticalMiles,
    bool IsClosing);

/// <summary>
/// Approximate local-tangent-plane CPA calculation for situational awareness.
/// This is not a collision-avoidance system and must not drive manoeuvres alone.
/// </summary>
public static class CpaCalculator
{
    public static CpaResult Calculate(
        VesselState ownShip,
        AisTarget target,
        DateTimeOffset now,
        TimeSpan maximumDataAge)
    {
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(target);
        if (maximumDataAge < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumDataAge));

        if (!ownShip.HasUsablePosition || !target.HasUsablePosition)
            return Unavailable("Own-ship or target position is unavailable.");
        if (!Usable(ownShip.LatitudeDegrees, now, maximumDataAge) ||
            !Usable(ownShip.LongitudeDegrees, now, maximumDataAge) ||
            !Usable(target.LatitudeDegrees, now, maximumDataAge) ||
            !Usable(target.LongitudeDegrees, now, maximumDataAge) ||
            !Usable(ownShip.CourseOverGroundDegrees, now, maximumDataAge) ||
            !Usable(ownShip.SpeedOverGroundKnots, now, maximumDataAge) ||
            !Usable(target.CourseOverGroundDegrees, now, maximumDataAge) ||
            !Usable(target.SpeedOverGroundKnots, now, maximumDataAge) ||
            now - target.LastReceivedAt > maximumDataAge)
            return Unavailable("Position, course, speed or AIS target data is stale or unavailable.");
        if (ownShip.SpeedOverGroundKnots!.Value < 0 || target.SpeedOverGroundKnots!.Value < 0 ||
            ownShip.CourseOverGroundDegrees!.Value is < 0 or > 360 ||
            target.CourseOverGroundDegrees!.Value is < 0 or > 360)
            return Unavailable("Course or speed values are outside valid navigation limits.");

        var ownPosition = new GeoPosition(ownShip.LatitudeDegrees!.Value, ownShip.LongitudeDegrees!.Value);
        var targetPosition = new GeoPosition(target.LatitudeDegrees!.Value, target.LongitudeDegrees!.Value);
        var meanLatitudeRadians = (ownPosition.LatitudeDegrees + targetPosition.LatitudeDegrees) *
            Math.PI / 360.0;
        var deltaLongitude = NormalizeLongitudeDelta(
            targetPosition.LongitudeDegrees - ownPosition.LongitudeDegrees);

        var east = deltaLongitude * Math.Cos(meanLatitudeRadians) * 60.0;
        var north = (targetPosition.LatitudeDegrees - ownPosition.LatitudeDegrees) * 60.0;
        var range = Math.Sqrt(east * east + north * north);

        var ownSpeed = ownShip.SpeedOverGroundKnots!.Value;
        var ownCourse = ownShip.CourseOverGroundDegrees!.Value * Math.PI / 180.0;
        var targetSpeed = target.SpeedOverGroundKnots!.Value;
        var targetCourse = target.CourseOverGroundDegrees!.Value * Math.PI / 180.0;

        var relativeEastVelocity = targetSpeed * Math.Sin(targetCourse) - ownSpeed * Math.Sin(ownCourse);
        var relativeNorthVelocity = targetSpeed * Math.Cos(targetCourse) - ownSpeed * Math.Cos(ownCourse);
        var velocitySquared = relativeEastVelocity * relativeEastVelocity +
            relativeNorthVelocity * relativeNorthVelocity;

        if (velocitySquared < 1e-12)
            return new CpaResult(true, null, range, null, range, false);

        var tcpaHours = -(east * relativeEastVelocity + north * relativeNorthVelocity) / velocitySquared;
        var cpaEast = east + relativeEastVelocity * tcpaHours;
        var cpaNorth = north + relativeNorthVelocity * tcpaHours;
        var cpa = Math.Sqrt(cpaEast * cpaEast + cpaNorth * cpaNorth);

        return new CpaResult(true, null, range, tcpaHours * 60.0, cpa, tcpaHours > 0);
    }

    private static bool Usable(DataValue<double>? value, DateTimeOffset now, TimeSpan maximumAge) =>
        value?.IsUsable == true && now - value.ReceivedAt <= maximumAge &&
        double.IsFinite(value.Value);

    private static double NormalizeLongitudeDelta(double degrees)
    {
        var normalized = degrees % 360;
        if (normalized > 180) normalized -= 360;
        if (normalized < -180) normalized += 360;
        return normalized;
    }

    private static CpaResult Unavailable(string reason) =>
        new(false, reason, null, null, null, false);
}
