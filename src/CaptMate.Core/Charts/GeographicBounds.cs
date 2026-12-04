using CaptMate.Core.Geo;

namespace CaptMate.Core.Charts;

/// <summary>
/// Geographic coverage rectangle. West greater than east represents a
/// rectangle crossing the antimeridian.
/// </summary>
public sealed record GeographicBounds
{
    public GeographicBounds(double west, double south, double east, double north)
    {
        if (!double.IsFinite(west) || west is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(west));
        if (!double.IsFinite(east) || east is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(east));
        if (!double.IsFinite(south) || south is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(south));
        if (!double.IsFinite(north) || north is < -90 or > 90 || south > north)
            throw new ArgumentOutOfRangeException(nameof(north));

        West = west;
        South = south;
        East = east;
        North = north;
    }

    public double West { get; }
    public double South { get; }
    public double East { get; }
    public double North { get; }
    public bool CrossesAntimeridian => West > East;

    public bool Contains(GeoPosition position)
    {
        if (position.LatitudeDegrees < South || position.LatitudeDegrees > North)
            return false;
        return CrossesAntimeridian
            ? position.LongitudeDegrees >= West || position.LongitudeDegrees <= East
            : position.LongitudeDegrees >= West && position.LongitudeDegrees <= East;
    }

    public bool Intersects(GeographicBounds other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (North < other.South || other.North < South)
            return false;

        return LongitudeSegments().Any(left =>
            other.LongitudeSegments().Any(right => left.Start <= right.End && right.Start <= left.End));
    }

    private IEnumerable<(double Start, double End)> LongitudeSegments()
    {
        if (!CrossesAntimeridian)
        {
            yield return (West, East);
            yield break;
        }

        yield return (West, 180);
        yield return (-180, East);
    }
}
