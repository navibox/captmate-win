using Microsoft.Data.Sqlite;

namespace CaptMate.Core.Charts;

public enum MbTilesScheme { Tms, Xyz }
public enum MbTilesTileStatus { Loaded, NotFound, InvalidCoordinate, EmptyTile }

public sealed record MbTilesMetadata(
    string Name,
    string Format,
    string? Description,
    string Attribution,
    MbTilesScheme Scheme,
    int MinimumZoom,
    int MaximumZoom,
    double? West,
    double? South,
    double? East,
    double? North,
    double? CenterLongitude,
    double? CenterLatitude,
    int? CenterZoom)
{
    public GeographicBounds? CoverageBounds =>
        West is { } west && South is { } south && East is { } east && North is { } north
            ? new GeographicBounds(west, south, east, north)
            : null;

    public string ContentType => Format.ToLowerInvariant() switch
    {
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        "webp" => "image/webp",
        "pbf" or "mvt" => "application/x-protobuf",
        _ => "application/octet-stream"
    };
}

public sealed record MbTilesTileResult(
    MbTilesTileStatus Status, byte[]? Content, string ContentType, string Attribution, string? Error)
{
    public bool IsAvailable => Status == MbTilesTileStatus.Loaded && Content is { Length: > 0 };
}

public sealed class MbTilesException : Exception
{
    public MbTilesException(string message) : base(message) { }
    public MbTilesException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Read-only MBTiles reader. The standard MBTiles default row scheme is TMS;
/// metadata scheme=xyz explicitly opts into XYZ row addressing.
/// </summary>
public sealed class MbTilesReader : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _sync = new();
    private bool _disposed;

    private MbTilesReader(SqliteConnection connection, MbTilesMetadata metadata)
    {
        _connection = connection;
        Metadata = metadata;
    }

    public MbTilesMetadata Metadata { get; }

    public static MbTilesReader Open(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("An MBTiles file path is required.", nameof(filePath));
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The MBTiles file was not found.", fullPath);

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString();

        SqliteConnection? connection = null;
        try
        {
            connection = new SqliteConnection(connectionString);
            connection.Open();
            ValidateTable(connection, "metadata", new[] { "name", "value" });
            ValidateTable(connection, "tiles", new[] { "zoom_level", "tile_column", "tile_row", "tile_data" });
            var metadata = ReadMetadata(connection);
            return new MbTilesReader(connection, metadata);
        }
        catch (MbTilesException)
        {
            connection?.Dispose();
            throw;
        }
        catch (Exception exception) when (exception is SqliteException or IOException or InvalidOperationException or FormatException)
        {
            connection?.Dispose();
            throw new MbTilesException($"The MBTiles database is invalid or unreadable: {exception.Message}", exception);
        }
    }

    public MbTilesTileResult ReadTile(TileCoordinate tile)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (tile.Zoom < Metadata.MinimumZoom || tile.Zoom > Metadata.MaximumZoom ||
                tile.Zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
                return Result(MbTilesTileStatus.InvalidCoordinate, null, "Tile zoom is outside the MBTiles range.");

            var count = 1 << tile.Zoom;
            if (tile.X < 0 || tile.X >= count || tile.Y < 0 || tile.Y >= count)
                return Result(MbTilesTileStatus.InvalidCoordinate, null, "Tile coordinates are outside the tile matrix.");

            var row = Metadata.Scheme == MbTilesScheme.Tms ? count - 1 - tile.Y : tile.Y;
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT tile_data FROM tiles
                WHERE zoom_level = $zoom AND tile_column = $column AND tile_row = $row
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$zoom", tile.Zoom);
            command.Parameters.AddWithValue("$column", tile.X);
            command.Parameters.AddWithValue("$row", row);
            var value = command.ExecuteScalar();
            if (value is null || value is DBNull)
                return Result(MbTilesTileStatus.NotFound, null, null);
            var bytes = (byte[])value;
            if (bytes.Length == 0)
                return Result(MbTilesTileStatus.EmptyTile, null, "The MBTiles database contains an empty tile.");
            return Result(MbTilesTileStatus.Loaded, bytes, null);
        }
    }

    private MbTilesTileResult Result(MbTilesTileStatus status, byte[]? content, string? error) =>
        new(status, content, Metadata.ContentType, Metadata.Attribution, error);

    private static void ValidateTable(SqliteConnection connection, string table, IReadOnlyCollection<string> requiredColumns)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info([{table}]);";
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
            columns.Add(reader.GetString(1));
        if (!requiredColumns.All(columns.Contains))
            throw new MbTilesException($"MBTiles table '{table}' is missing one or more required columns.");
    }

    private static MbTilesMetadata ReadMetadata(SqliteConnection connection)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name, value FROM metadata;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                    values[reader.GetString(0)] = reader.GetString(1);
            }
        }

        string Required(string key)
        {
            if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                throw new MbTilesException($"MBTiles metadata is missing required '{key}'.");
            return value.Trim();
        }

        var format = Required("format").ToLowerInvariant();
        if (format is not ("png" or "jpg" or "jpeg" or "webp" or "pbf" or "mvt"))
            throw new MbTilesException($"MBTiles format '{format}' is not supported by this reader.");

        var scheme = values.TryGetValue("scheme", out var schemeText) &&
            string.Equals(schemeText.Trim(), "xyz", StringComparison.OrdinalIgnoreCase)
                ? MbTilesScheme.Xyz : MbTilesScheme.Tms;
        if (values.TryGetValue("scheme", out schemeText) &&
            !string.IsNullOrWhiteSpace(schemeText) &&
            !string.Equals(schemeText.Trim(), "xyz", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(schemeText.Trim(), "tms", StringComparison.OrdinalIgnoreCase))
            throw new MbTilesException($"Unknown MBTiles scheme '{schemeText}'.");

        var minZoom = ParseZoom(values, "minzoom", 0);
        var maxZoom = ParseZoom(values, "maxzoom", WebMercatorProjection.MaximumTileZoom);
        if (minZoom > maxZoom)
            throw new MbTilesException("MBTiles minzoom must not exceed maxzoom.");

        double? west = null, south = null, east = null, north = null;
        if (values.TryGetValue("bounds", out var boundsText) && !string.IsNullOrWhiteSpace(boundsText))
        {
            var parts = boundsText.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 4 ||
                !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) ||
                !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ||
                !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var e) ||
                !double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ||
                !double.IsFinite(w) || !double.IsFinite(s) || !double.IsFinite(e) || !double.IsFinite(n) ||
                w is < -180 or > 180 || e is < -180 or > 180 ||
                s is < -90 or > 90 || n is < -90 or > 90 || s > n)
                throw new MbTilesException("MBTiles bounds metadata is invalid.");
            (west, south, east, north) = (w, s, e, n);
        }

        double? centerLon = null, centerLat = null;
        int? centerZoom = null;
        if (values.TryGetValue("center", out var centerText) && !string.IsNullOrWhiteSpace(centerText))
        {
            var parts = centerText.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 3 ||
                !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lon) ||
                !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat) ||
                !int.TryParse(parts[2], out var zoom) ||
                lon is < -180 or > 180 || lat is < -90 or > 90 || zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
                throw new MbTilesException("MBTiles center metadata is invalid.");
            (centerLon, centerLat, centerZoom) = (lon, lat, zoom);
        }

        return new MbTilesMetadata(Required("name"), format,
            values.GetValueOrDefault("description"), values.GetValueOrDefault("attribution") ?? "",
            scheme, minZoom, maxZoom, west, south, east, north, centerLon, centerLat, centerZoom);
    }

    private static int ParseZoom(IReadOnlyDictionary<string, string> values, string key, int fallback)
    {
        if (!values.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text))
            return fallback;
        if (!int.TryParse(text, out var zoom) || zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
            throw new MbTilesException($"MBTiles {key} metadata is invalid.");
        return zoom;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _connection.Dispose();
        }
    }
}
