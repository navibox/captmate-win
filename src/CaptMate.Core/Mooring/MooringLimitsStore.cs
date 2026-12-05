using System.Text.Json;

namespace CaptMate.Core.Mooring;

/// <summary>
/// Persists per-user mooring advisory thresholds. Invalid or partially corrupt
/// settings are rejected; the caller may explicitly fall back to safe defaults.
/// </summary>
public sealed class MooringLimitsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public MooringLimitsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A mooring limits file path is required.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<MooringLimits> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
            return MooringLimits.Default;

        try
        {
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var limits = await JsonSerializer.DeserializeAsync<MooringLimits>(
                stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (limits is null)
                throw new InvalidDataException("Mooring limits file contains an empty JSON value.");
            var errors = limits.Validate();
            if (errors.Count > 0)
                throw new InvalidDataException(string.Join(" ", errors));
            return limits;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Mooring limits JSON is invalid: {exception.Message}", exception);
        }
    }

    public async Task SaveAsync(MooringLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var errors = limits.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(limits));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 4096,
                    FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(stream, limits, JsonOptions, cancellationToken)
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
}
