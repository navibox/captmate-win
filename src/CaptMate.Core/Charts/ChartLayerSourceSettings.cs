namespace CaptMate.Core.Charts;

/// <summary>
/// Persistable source binding for a raster chart layer. Runtime readers and
/// network clients are deliberately kept out of this settings model.
/// </summary>
public sealed record ChartLayerSourceSettings
{
    public ChartLayer Layer { get; init; }
    public TileSourceDefinition? OnlineTileSource { get; init; }
    public string? OfflineMbTilesPath { get; init; }

    public ChartLayerSourceSettings(
        ChartLayer layer,
        TileSourceDefinition? onlineTileSource = null,
        string? offlineMbTilesPath = null)
    {
        Layer = layer ?? throw new ArgumentNullException(nameof(layer));
        OnlineTileSource = onlineTileSource;
        OfflineMbTilesPath = offlineMbTilesPath;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Layer is null)
            errors.Add("A chart layer source must include layer metadata.");
        else
        {
            errors.AddRange(Layer.Validate());
            if (Layer.Kind != ChartLayerKind.RasterTiles)
                errors.Add($"Layer '{Layer.Id}' must be a raster tile layer to have a tile source.");
        }

        if (OnlineTileSource is not null && !string.IsNullOrWhiteSpace(OfflineMbTilesPath))
            errors.Add("A raster layer cannot use online and offline sources simultaneously.");
        if (OnlineTileSource is null && OfflineMbTilesPath is null)
            errors.Add("A raster layer must define either an online tile source or an offline MBTiles path.");
        if (OfflineMbTilesPath is not null && string.IsNullOrWhiteSpace(OfflineMbTilesPath))
            errors.Add("Offline MBTiles path cannot be empty.");
        if (OnlineTileSource is not null)
            errors.AddRange(OnlineTileSource.Validate());
        return errors;
    }
}
