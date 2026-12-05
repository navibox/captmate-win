using System.Text.Json;

namespace CaptMate.Core.S57;

/// <summary>Persistent user preferences for the simplified ENC display workspace.</summary>
public sealed record S52DisplayPreferences
{
    public S52DisplayPreferences(
        S52ColorScheme colorScheme = S52ColorScheme.Day,
        double safetyDepthMeters = 5,
        double shallowDepthMeters = 2)
    {
        if (!Enum.IsDefined(colorScheme))
            throw new ArgumentOutOfRangeException(nameof(colorScheme));
        _ = new S52DisplaySettings(safetyDepthMeters, shallowDepthMeters);
        ColorScheme = colorScheme;
        SafetyDepthMeters = safetyDepthMeters;
        ShallowDepthMeters = shallowDepthMeters;
    }

    public S52ColorScheme ColorScheme { get; }
    public double SafetyDepthMeters { get; }
    public double ShallowDepthMeters { get; }
    public static S52DisplayPreferences Default { get; } = new();
    public S52DisplaySettings ToDisplaySettings() =>
        new(SafetyDepthMeters, ShallowDepthMeters);
}

/// <summary>
/// Stores small ENC presentation preferences as an atomically replaced JSON file.
/// This persists user display preferences only; it does not contain chart or permit data.
/// </summary>
public sealed class S52DisplayPreferencesStore
{
    private const int MaximumFileBytes = 16 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
    private readonly string _path;

    public S52DisplayPreferencesStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    }

    public async Task<S52DisplayPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return S52DisplayPreferences.Default;
        var info = new FileInfo(_path);
        if (info.Length is <= 0 or > MaximumFileBytes)
            throw new InvalidDataException("ENC display preferences file size is invalid.");

        await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var preferences = await JsonSerializer.DeserializeAsync<S52DisplayPreferences>(
            stream, JsonOptions, cancellationToken).ConfigureAwait(false);
        return preferences ?? throw new InvalidDataException("ENC display preferences file is empty.");
    }

    public async Task SaveAsync(
        S52DisplayPreferences preferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _ = new S52DisplayPreferences(preferences.ColorScheme,
            preferences.SafetyDepthMeters, preferences.ShallowDepthMeters);

        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, preferences, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
