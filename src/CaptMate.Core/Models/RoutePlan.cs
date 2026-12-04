using CaptMate.Core.Geo;

namespace CaptMate.Core.Models;

/// <summary>
/// Ordered route definition. It contains planned waypoints only; it does not
/// imply that any leg is safe, surveyed or approved for navigation.
/// </summary>
public sealed record RoutePlan
{
    public RoutePlan(string id, string name, IEnumerable<RouteWaypoint> waypoints)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(waypoints);
        var items = waypoints.ToArray();
        if (items.Length < 2)
            throw new ArgumentException("A route requires at least two waypoints.", nameof(waypoints));
        if (items.Any(item => item is null))
            throw new ArgumentException("A route cannot contain a null waypoint.", nameof(waypoints));
        if (items.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw new ArgumentException("Waypoint IDs must be unique within a route.", nameof(waypoints));

        Id = id;
        Name = name;
        Waypoints = items;
    }

    public string Id { get; }
    public string Name { get; }
    public IReadOnlyList<RouteWaypoint> Waypoints { get; }
    public int LegCount => Waypoints.Count - 1;
    public double TotalDistanceNauticalMiles =>
        Enumerable.Range(0, LegCount).Sum(index =>
            NavigationMath.DistanceNauticalMiles(Waypoints[index].Position, Waypoints[index + 1].Position));
}
