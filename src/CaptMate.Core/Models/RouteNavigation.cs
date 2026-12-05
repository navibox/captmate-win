using CaptMate.Core.Geo;

namespace CaptMate.Core.Models;

public sealed record RouteNavigationResult(
    int LegIndex,
    double LegBearingTrueDegrees,
    double DistanceToWaypointNauticalMiles,
    double CrossTrackErrorNauticalMiles,
    double AlongTrackDistanceNauticalMiles,
    double RemainingRouteDistanceNauticalMiles,
    DateTimeOffset? EstimatedArrivalAt,
    bool HasValidSpeed);

public static class RouteNavigation
{
    public static RouteNavigationResult Calculate(
        RoutePlan route,
        int legIndex,
        GeoPosition ownShipPosition,
        DataValue<double>? speedOverGroundKnots,
        DateTimeOffset now,
        TimeSpan? maximumSpeedAge = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (legIndex < 0 || legIndex >= route.LegCount)
            throw new ArgumentOutOfRangeException(nameof(legIndex));

        var start = route.Waypoints[legIndex].Position;
        var end = route.Waypoints[legIndex + 1].Position;
        var distanceToWaypoint = NavigationMath.DistanceNauticalMiles(ownShipPosition, end);
        var remaining = distanceToWaypoint;
        for (var index = legIndex + 1; index < route.LegCount; index++)
            remaining += NavigationMath.DistanceNauticalMiles(
                route.Waypoints[index].Position, route.Waypoints[index + 1].Position);

        var speedAgeLimit = maximumSpeedAge ?? TimeSpan.FromSeconds(30);
        if (speedAgeLimit < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumSpeedAge));
        var validSpeed = speedOverGroundKnots?.IsUsable == true &&
            speedOverGroundKnots.Value > 0 && double.IsFinite(speedOverGroundKnots.Value) &&
            now - speedOverGroundKnots.ReceivedAt <= speedAgeLimit;
        DateTimeOffset? eta = null;
        if (validSpeed)
        {
            var seconds = remaining / speedOverGroundKnots!.Value * 3600.0;
            if (double.IsFinite(seconds) && seconds <= TimeSpan.MaxValue.TotalSeconds)
                eta = now.AddSeconds(seconds);
        }

        return new RouteNavigationResult(
            legIndex,
            NavigationMath.InitialBearingDegrees(start, end),
            distanceToWaypoint,
            NavigationMath.CrossTrackErrorNauticalMiles(start, end, ownShipPosition),
            NavigationMath.AlongTrackDistanceNauticalMiles(start, end, ownShipPosition),
            remaining,
            eta,
            validSpeed);
    }
}
