using System.Text.Json;

namespace CaptMate.Core.Mooring;

/// <summary>
/// Atomically persists named vessel geometry profiles for the mooring workspace.
/// Profiles contain operator-entered values and are not independently verified.
/// </summary>
public sealed class MooringVesselProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public MooringVesselProfileStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A vessel profile file path is required.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<IReadOnlyList<MooringVesselProfile>> LoadAllAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
            return Array.Empty<MooringVesselProfile>();

        try
        {
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var profiles = await JsonSerializer.DeserializeAsync<List<MooringVesselProfile>>(
                stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (profiles is null)
                throw new InvalidDataException("Vessel profile file contains an empty JSON value.");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var profile in profiles)
            {
                if (profile is null)
                    throw new InvalidDataException("Vessel profile file contains a null entry.");
                var errors = profile.Validate();
                if (errors.Count > 0)
                    throw new InvalidDataException(string.Join(" ", errors));
                if (!ids.Add(profile.Id))
                    throw new InvalidDataException($"Duplicate vessel profile ID '{profile.Id}'.");
            }
            return profiles.AsReadOnly();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Vessel profile JSON is invalid: {exception.Message}", exception);
        }
    }

    public async Task SaveAsync(
        MooringVesselProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = profile.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(profile));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profiles = (await LoadAllAsync(cancellationToken).ConfigureAwait(false)).ToList();
            var index = profiles.FindIndex(item => item.Id == profile.Id);
            if (index >= 0)
                profiles[index] = profile with { Name = profile.Name.Trim() };
            else
                profiles.Add(profile with { Name = profile.Name.Trim() });
            await WriteAsync(profiles, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A vessel profile ID is required.", nameof(id));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profiles = (await LoadAllAsync(cancellationToken).ConfigureAwait(false)).ToList();
            var removed = profiles.RemoveAll(item => item.Id == id) > 0;
            if (removed)
                await WriteAsync(profiles, cancellationToken).ConfigureAwait(false);
            return removed;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task WriteAsync(
        IReadOnlyList<MooringVesselProfile> profiles,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 8192,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, profiles, JsonOptions, cancellationToken)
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
}
