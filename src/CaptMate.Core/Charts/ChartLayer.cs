namespace CaptMate.Core.Charts;

public enum ChartLayerKind
{
    RasterTiles,
    VectorTiles,
    Enc,
    Overlay
}

/// <summary>
/// Presentation metadata for one independently switchable chart/data layer.
/// This model contains no renderer or chart data.
/// </summary>
public sealed record ChartLayer
{
    public ChartLayer(
        string id,
        string name,
        ChartLayerKind kind,
        bool isVisible = true,
        double opacity = 1.0,
        int zIndex = 0,
        string? attribution = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (!double.IsFinite(opacity) || opacity is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(opacity));

        Id = id;
        Name = name;
        Kind = kind;
        IsVisible = isVisible;
        Opacity = opacity;
        ZIndex = zIndex;
        Attribution = attribution;
    }

    public string Id { get; }
    public string Name { get; }
    public ChartLayerKind Kind { get; }
    public bool IsVisible { get; init; }
    public double Opacity { get; init; }
    public int ZIndex { get; init; }
    public string? Attribution { get; init; }
}
