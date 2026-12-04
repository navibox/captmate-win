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

    /// <summary>Returns whether this coverage intersects an XYZ tile footprint.</summary>
    public bool IntersectsTile(TileCoordinate tile)
    {
        if (tile.Zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
            throw new ArgumentOutOfRangeException(nameof(tile));
        var count = 1 << tile.Zoom;
        if (tile.X < 0 || tile.X >= count || tile.Y < 0 || tile.Y >= count)
            throw new ArgumentOutOfRangeException(nameof(tile));

        var westNorth = WebMercatorProjection.Unproject(
            new MapPoint(tile.X * 256.0, tile.Y * 256.0), tile.Zoom);
        var eastSouth = WebMercatorProjection.Unproject(
            new MapPoint((tile.X + 1) * 256.0, (tile.Y + 1) * 256.0), tile.Zoom);
        return Intersects(new GeographicBounds(
            westNorth.LongitudeDegrees, eastSouth.LatitudeDegrees,
            eastSouth.LongitudeDegrees, westNorth.LatitudeDegrees));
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
