using System.Text.Json;

namespace CaptMate.Core.Networking;

/// <summary>
/// Per-user persistence for validated NMEA source profiles. Writes replace
/// the destination atomically and never contain active socket state.
/// </summary>
public sealed class NmeaConnectionProfileStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _filePath;

    public NmeaConnectionProfileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<IReadOnlyList<NmeaConnectionProfile>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
            return Array.Empty<NmeaConnectionProfile>();

        try
        {
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var profiles = await JsonSerializer.DeserializeAsync<NmeaConnectionProfile[]>(stream, Options, cancellationToken)
                .ConfigureAwait(false) ?? Array.Empty<NmeaConnectionProfile>();
            ValidateProfiles(profiles);
            return profiles;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Saved NMEA source profiles contain invalid JSON.", exception);
        }
    }

    public async Task SaveAsync(
        IEnumerable<NmeaConnectionProfile> profiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var items = profiles.ToArray();
        ValidateProfiles(items);

        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(_filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await JsonSerializer.SerializeAsync(stream, items, Options, cancellationToken).ConfigureAwait(false);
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

    private static void ValidateProfiles(IReadOnlyList<NmeaConnectionProfile> profiles)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in profiles)
        {
            if (profile is null)
                throw new ArgumentException("NMEA profile collection cannot contain null entries.", nameof(profiles));
            var errors = profile.Validate();
            if (errors.Count > 0)
                throw new ArgumentException(string.Join(" ", errors), nameof(profiles));
            if (!ids.Add(profile.Id))
                throw new ArgumentException($"Duplicate NMEA source ID '{profile.Id}'.", nameof(profiles));
        }
    }
}
