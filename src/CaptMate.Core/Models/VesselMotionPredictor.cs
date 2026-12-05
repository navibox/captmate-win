using CaptMate.Core.Geo;

namespace CaptMate.Core.Models;

public sealed record VesselMotionPoint(TimeSpan Elapsed, GeoPosition Position);

public sealed record VesselMotionPrediction(
    IReadOnlyList<VesselMotionPoint> Points,
    bool TurnRateApplied,
    string QualityNote);

/// <summary>
/// Short-horizon constant-speed/constant-ROT kinematic projection in a local
/// tangent plane. It is an estimate, not a manoeuvring or collision model.
/// </summary>
public static class VesselMotionPredictor
{
    public static VesselMotionPrediction Predict(
        GeoPosition start,
        DataValue<double>? courseOverGround,
        DataValue<double>? speedOverGroundKnots,
        DataValue<double>? rateOfTurnDegreesPerMinute,
        DateTimeOffset now,
        TimeSpan maximumDataAge,
        TimeSpan horizon,
        TimeSpan interval)
    {
        if (maximumDataAge < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumDataAge));
        if (horizon <= TimeSpan.Zero || horizon > TimeSpan.FromHours(6))
            throw new ArgumentOutOfRangeException(nameof(horizon), "Prediction horizon must be within 0..6 hours.");
        if (interval <= TimeSpan.Zero || interval > horizon)
            throw new ArgumentOutOfRangeException(nameof(interval));

        if (!Usable(courseOverGround, now, maximumDataAge) ||
            !Usable(speedOverGroundKnots, now, maximumDataAge) ||
            courseOverGround!.Value is < 0 or > 360 ||
            speedOverGroundKnots!.Value < 0)
            throw new InvalidOperationException("Fresh usable course and non-negative speed are required for motion prediction.");

        var turnApplied = Usable(rateOfTurnDegreesPerMinute, now, maximumDataAge);
        var rate = turnApplied ? rateOfTurnDegreesPerMinute!.Value : 0;
        var speed = speedOverGroundKnots!.Value;
        var initialCourse = NavigationMath.NormalizeBearing(courseOverGround!.Value) * Math.PI / 180.0;
        var angularRatePerHour = rate * Math.PI / 180.0 * 60.0;
        var latitudeRadians = start.LatitudeDegrees * Math.PI / 180.0;
        var longitudeScale = Math.Cos(latitudeRadians);
        if (Math.Abs(longitudeScale) < 1e-6)
            throw new InvalidOperationException("Local tangent-plane prediction is unavailable near the poles.");

        var points = new List<VesselMotionPoint>();
        for (var elapsed = interval; elapsed <= horizon; elapsed += interval)
        {
            var hours = elapsed.TotalHours;
            double east;
            double north;
            if (Math.Abs(angularRatePerHour) < 1e-10)
            {
                east = speed * hours * Math.Sin(initialCourse);
                north = speed * hours * Math.Cos(initialCourse);
            }
            else
            {
                var finalCourse = initialCourse + angularRatePerHour * hours;
                east = speed / angularRatePerHour * (Math.Cos(initialCourse) - Math.Cos(finalCourse));
                north = speed / angularRatePerHour * (Math.Sin(finalCourse) - Math.Sin(initialCourse));
            }

            var latitude = start.LatitudeDegrees + north / 60.0;
            var longitude = start.LongitudeDegrees + east / (60.0 * longitudeScale);
            if (latitude is < -90 or > 90)
                throw new InvalidOperationException("Predicted position exceeds geographic latitude limits.");
            longitude = ((longitude + 180) % 360 + 360) % 360 - 180;
            points.Add(new VesselMotionPoint(elapsed, new GeoPosition(latitude, longitude)));
        }

        return new VesselMotionPrediction(points, turnApplied,
            turnApplied
                ? "Estimated using constant speed and reported rate of turn."
                : "Estimated using constant course and speed; no usable rate-of-turn input was available.");
    }

    private static bool Usable(DataValue<double>? value, DateTimeOffset now, TimeSpan maximumAge) =>
        value?.IsUsable == true && now - value.ReceivedAt <= maximumAge && double.IsFinite(value.Value);
}
