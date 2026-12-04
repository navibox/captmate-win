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

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
            errors.Add("Chart layer ID is required.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("Chart layer name is required.");
        if (!Enum.IsDefined(Kind))
            errors.Add($"Chart layer '{Id}' has an unsupported kind.");
        if (!double.IsFinite(Opacity) || Opacity is < 0 or > 1)
            errors.Add($"Chart layer '{Id}' opacity must be within 0..1.");
        return errors;
    }
}
