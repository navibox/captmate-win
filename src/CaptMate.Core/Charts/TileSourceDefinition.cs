using System.Globalization;
using CaptMate.Core.Charts;

namespace CaptMate.Core.Charts;

/// <summary>
/// Configuration for a standard XYZ/TMS raster tile endpoint.
/// Supported URL tokens are {z}, {x} and {y}; no network request is made here.
/// </summary>
public sealed record TileSourceDefinition
{
    public TileSourceDefinition(
        string id,
        string name,
        string urlTemplate,
        string attribution,
        int minimumZoom = 0,
        int maximumZoom = 18,
        int tileSize = 256,
        TileYOrigin yOrigin = TileYOrigin.TopLeft)
    {
        Id = id;
        Name = name;
        UrlTemplate = urlTemplate;
        Attribution = attribution;
        MinimumZoom = minimumZoom;
        MaximumZoom = maximumZoom;
        TileSize = tileSize;
        YOrigin = yOrigin;
    }

    public string Id { get; }
    public string Name { get; }
    public string UrlTemplate { get; }
    public string Attribution { get; }
    public int MinimumZoom { get; }
    public int MaximumZoom { get; }
    public int TileSize { get; }
    public TileYOrigin YOrigin { get; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
            errors.Add("A tile source ID is required.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("A tile source name is required.");
        if (string.IsNullOrWhiteSpace(Attribution))
            errors.Add("The chart provider attribution is required.");
        if (MinimumZoom < 0 || MaximumZoom > WebMercatorProjection.MaximumTileZoom ||
            MinimumZoom > MaximumZoom)
            errors.Add($"Zoom range must be within 0..{WebMercatorProjection.MaximumTileZoom}, with minimum not greater than maximum.");
        if (TileSize is < 1 or > 4096)
            errors.Add("Tile size must be between 1 and 4096 pixels.");
        if (!Enum.IsDefined(YOrigin))
            errors.Add("The tile Y origin is not supported.");

        if (string.IsNullOrWhiteSpace(UrlTemplate))
        {
            errors.Add("A tile URL template is required.");
        }
        else
        {
            foreach (var token in new[] { "{z}", "{x}", "{y}" })
            {
                if (!UrlTemplate.Contains(token, StringComparison.Ordinal))
                    errors.Add($"The tile URL template must contain the {token} token.");
            }

            var expanded = UrlTemplate.Replace("{z}", "1", StringComparison.Ordinal)
                .Replace("{x}", "1", StringComparison.Ordinal)
                .Replace("{y}", "1", StringComparison.Ordinal);
            if (expanded.Contains('{') || expanded.Contains('}'))
                errors.Add("The tile URL template contains an unsupported token.");
            else if (!Uri.TryCreate(expanded, UriKind.Absolute, out var uri) ||
                     (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
                     string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
                errors.Add("Tile URL must be an absolute HTTP or HTTPS URL without embedded credentials.");
        }

        return errors;
    }

    public bool TryBuildTileUri(TileCoordinate tile, out Uri? uri, out string? error)
    {
        uri = null;
        var validationErrors = Validate();
        if (validationErrors.Count > 0)
        {
            error = string.Join(" ", validationErrors);
            return false;
        }

        if (tile.Zoom < MinimumZoom || tile.Zoom > MaximumZoom ||
            tile.Zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
        {
            error = "The requested tile zoom is outside this source's supported range.";
            return false;
        }

        var tileCount = 1 << tile.Zoom;
        if (tile.X < 0 || tile.X >= tileCount || tile.Y < 0 || tile.Y >= tileCount)
        {
            error = "The requested tile coordinates are outside the XYZ tile matrix.";
            return false;
        }

        var y = YOrigin == TileYOrigin.BottomLeft ? tileCount - 1 - tile.Y : tile.Y;
        var expanded = UrlTemplate
            .Replace("{z}", tile.Zoom.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{x}", tile.X.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{y}", y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        if (!Uri.TryCreate(expanded, UriKind.Absolute, out uri))
        {
            error = "The expanded tile URL is invalid.";
            uri = null;
            return false;
        }

        error = null;
        return true;
    }
}

public enum TileYOrigin
{
    TopLeft,
    BottomLeft
}
