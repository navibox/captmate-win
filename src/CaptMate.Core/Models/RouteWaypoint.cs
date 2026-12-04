using CaptMate.Core.Geo;

namespace CaptMate.Core.Models;

public sealed record RouteWaypoint
{
    public RouteWaypoint(string id, string name, GeoPosition position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Id = id;
        Name = name;
        Position = position;
    }

    public string Id { get; }
    public string Name { get; }
    public GeoPosition Position { get; }
}
