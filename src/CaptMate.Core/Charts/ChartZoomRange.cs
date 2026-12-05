namespace CaptMate.Core.Charts;

/// <summary>Inclusive zoom coverage advertised by an active chart source.</summary>
public readonly record struct ChartZoomRange
{
    public ChartZoomRange(int minimum, int maximum)
    {
        if (minimum < 0 || maximum > WebMercatorProjection.MaximumTileZoom || minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum), "Zoom range must be within the supported tile matrix and minimum must not exceed maximum.");
        Minimum = minimum;
        Maximum = maximum;
    }

    public int Minimum { get; }
    public int Maximum { get; }

    public bool Contains(int zoom) => zoom >= Minimum && zoom <= Maximum;
    public int Clamp(int zoom) => Math.Clamp(zoom, Minimum, Maximum);
}
