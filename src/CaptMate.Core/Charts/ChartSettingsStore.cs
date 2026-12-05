using System.Text.Json;
using System.Text.Json.Serialization;
using CaptMate.Core.Geo;

namespace CaptMate.Core.Charts;

public sealed record ChartUserSettings
{
    public TileSourceDefinition? TileSource { get; init; }
    public string? OfflineMbTilesPath { get; init; }
    public IReadOnlyList<ChartLayer> Layers { get; init; } = Array.Empty<ChartLayer>();
    public IReadOnlyList<ChartLayerSourceSettings> LayerSources { get; init; } = Array.Empty<ChartLayerSourceSettings>();
    public GeoPosition Center { get; init; } = new(0, 0);
    public int Zoom { get; init; } = 3;
    public double CpaMinimumDistanceNauticalMiles { get; init; } = 1.0;
    public int CpaWarningHorizonMinutes { get; init; } = 20;
    public double S52SafetyDepthMeters { get; init; } = 5.0;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
            errors.Add($"Chart zoom must be within 0..{WebMercatorProjection.MaximumTileZoom}.");
        if (!double.IsFinite(CpaMinimumDistanceNauticalMiles) || CpaMinimumDistanceNauticalMiles <= 0)
            errors.Add("CPA advisory distance threshold must be a finite positive number.");
        if (CpaWarningHorizonMinutes is < 1 or > 360)
            errors.Add("CPA advisory horizon must be within 1..360 minutes.");
        if (!double.IsFinite(S52SafetyDepthMeters) || S52SafetyDepthMeters <= 0 || S52SafetyDepthMeters > 1000)
            errors.Add("S-52 display safety depth must be a finite value within 0..1000 metres.");
        if (!double.IsFinite(Center.LatitudeDegrees) ||
            Center.LatitudeDegrees is < -90 or > 90 ||
            !double.IsFinite(Center.LongitudeDegrees) ||
            Center.LongitudeDegrees is < -180 or > 180)
            errors.Add("Chart center coordinates are invalid.");
        if (TileSource is not null && !string.IsNullOrWhiteSpace(OfflineMbTilesPath))
            errors.Add("Only one chart source can be active in saved settings.");
        if (TileSource is not null)
            errors.AddRange(TileSource.Validate());
        if (OfflineMbTilesPath is not null && string.IsNullOrWhiteSpace(OfflineMbTilesPath))
            errors.Add("Offline MBTiles path cannot be empty.");
        if (LayerSources is null)
            errors.Add("Chart layer source collection cannot be null.");
        else
        {
            var sourceLayerIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in LayerSources)
            {
                if (source is null)
                {
                    errors.Add("Chart layer source collection cannot contain null entries.");
                    continue;
                }
                errors.AddRange(source.Validate());
                if (source.Layer is not null && !sourceLayerIds.Add(source.Layer.Id))
                    errors.Add($"Duplicate chart layer source for layer '{source.Layer.Id}'.");
            }
        }

        if (Layers is null)
            errors.Add("Chart layer collection cannot be null.");
        else
        {
            var layerIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var layer in Layers)
            {
                if (layer is null)
                {
                    errors.Add("Chart layer collection cannot contain null entries.");
                    continue;
                }
                errors.AddRange(layer.Validate());
                if (!layerIds.Add(layer.Id))
                    errors.Add($"Duplicate chart layer ID '{layer.Id}'.");
            }
        }
        return errors;
    }
}

public enum ChartSettingsLoadStatus
{
    Loaded,
    NotFound,
    Invalid,
    IoError
}

public sealed record ChartSettingsLoadResult(
    ChartSettingsLoadStatus Status,
    ChartUserSettings Settings,
    string? Error);

/// <summary>
/// Stores per-user chart preferences as JSON. Writes use a same-directory
/// temporary file and atomic replacement so interrupted saves do not truncate
/// the previous settings file.
/// </summary>
public sealed class ChartSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new GeoPositionJsonConverter() }
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public ChartSettingsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A settings file path is required.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<ChartSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
            return new ChartSettingsLoadResult(ChartSettingsLoadStatus.NotFound, new ChartUserSettings(), null);

        try
        {
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var settings = await JsonSerializer.DeserializeAsync<ChartUserSettings>(
                stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (settings is null)
                return Invalid("The chart settings file contains an empty JSON value.");

            var errors = settings.Validate();
            if (errors.Count > 0)
                return Invalid(string.Join(" ", errors));

            return new ChartSettingsLoadResult(ChartSettingsLoadStatus.Loaded, settings, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException exception)
        {
            return Invalid($"The chart settings JSON is invalid: {exception.Message}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ChartSettingsLoadResult(ChartSettingsLoadStatus.IoError,
                new ChartUserSettings(), exception.Message);
        }
    }

    public async Task SaveAsync(ChartUserSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(settings));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken)
                        .ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(temporaryPath, _filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }


    private sealed class GeoPositionJsonConverter : JsonConverter<GeoPosition>
    {
        public override GeoPosition Read(ref Utf8JsonReader reader, Type typeToConvert,
            JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (!TryGetNumber(root, "latitudeDegrees", out var latitude) ||
                !TryGetNumber(root, "longitudeDegrees", out var longitude))
                throw new JsonException("Chart center must contain latitudeDegrees and longitudeDegrees.");
            try
            {
                return new GeoPosition(latitude, longitude);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new JsonException("Chart center coordinates are outside the valid range.", exception);
            }
        }

        public override void Write(Utf8JsonWriter writer, GeoPosition value,
            JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("latitudeDegrees", value.LatitudeDegrees);
            writer.WriteNumber("longitudeDegrees", value.LongitudeDegrees);
            writer.WriteEndObject();
        }

        private static bool TryGetNumber(JsonElement element, string name, out double value)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetDouble(out value))
                    return true;
            }
            value = 0;
            return false;
        }
    }

    private static ChartSettingsLoadResult Invalid(string error) =>
        new(ChartSettingsLoadStatus.Invalid, new ChartUserSettings(), error);
}
