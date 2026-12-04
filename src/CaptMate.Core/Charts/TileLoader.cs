using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace CaptMate.Core.Charts;

public enum TileLoadStatus
{
    LoadedFromCache,
    Downloaded,
    NotFound,
    HttpError,
    NetworkError,
    InvalidSource,
    TooLarge
}

public sealed record TileLoadResult(
    TileLoadStatus Status,
    byte[]? Content,
    string? ContentType,
    string Attribution,
    string? Error)
{
    public bool IsAvailable => Content is { Length: > 0 } &&
        Status is TileLoadStatus.LoadedFromCache or TileLoadStatus.Downloaded;
}

/// <summary>
/// Downloads HTTP(S) map tiles and optionally stores their original bytes in a
/// disk cache. The service does not interpret, endorse or certify chart content.
/// </summary>
public sealed class TileLoader : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly string? _cacheRoot;
    private readonly long _maximumTileBytes;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _tileLocks = new();

    public TileLoader(
        string? cacheDirectory = null,
        HttpClient? httpClient = null,
        long maximumTileBytes = 8 * 1024 * 1024)
    {
        if (maximumTileBytes is < 1024 or > 64 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maximumTileBytes));

        _maximumTileBytes = maximumTileBytes;
        _cacheRoot = string.IsNullOrWhiteSpace(cacheDirectory)
            ? null
            : Path.GetFullPath(cacheDirectory);
        _httpClient = httpClient ?? new HttpClient();
        _ownsClient = httpClient is null;
    }

    public async Task<TileLoadResult> LoadAsync(
        TileSourceDefinition source,
        TileCoordinate tile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var errors = source.Validate();
        if (errors.Count > 0)
            return Failure(TileLoadStatus.InvalidSource, source, string.Join(" ", errors));

        if (!source.TryBuildTileUri(tile, out var uri, out var uriError))
            return Failure(TileLoadStatus.InvalidSource, source, uriError ?? "Invalid tile coordinates.");

        var cachePath = GetCachePath(source, tile);
        if (cachePath is not null)
        {
            var cached = await TryReadCacheAsync(cachePath, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
                return new TileLoadResult(TileLoadStatus.LoadedFromCache, cached, null, source.Attribution, null);
        }

        try
        {
            using var response = await _httpClient.GetAsync(uri!, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound ||
                response.StatusCode == System.Net.HttpStatusCode.Gone)
                return Failure(TileLoadStatus.NotFound, source, $"Tile server returned HTTP {(int)response.StatusCode}.");

            if (!response.IsSuccessStatusCode)
                return Failure(TileLoadStatus.HttpError, source, $"Tile server returned HTTP {(int)response.StatusCode}.");

            if (response.Content.Headers.ContentLength is long contentLength && contentLength > _maximumTileBytes)
                return Failure(TileLoadStatus.TooLarge, source, $"Tile exceeds the {_maximumTileBytes} byte limit.");

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var output = new MemoryStream();
            var buffer = new byte[32 * 1024];
            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (output.Length + read > _maximumTileBytes)
                    return Failure(TileLoadStatus.TooLarge, source, $"Tile exceeds the {_maximumTileBytes} byte limit.");
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            var bytes = output.ToArray();
            if (bytes.Length == 0)
                return Failure(TileLoadStatus.HttpError, source, "Tile server returned an empty tile.");

            if (cachePath is not null)
                await WriteCacheAsync(cachePath, bytes, cancellationToken).ConfigureAwait(false);

            return new TileLoadResult(TileLoadStatus.Downloaded, bytes,
                response.Content.Headers.ContentType?.MediaType, source.Attribution, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            return Failure(TileLoadStatus.NetworkError, source, exception.Message);
        }
        catch (IOException exception)
        {
            return Failure(TileLoadStatus.NetworkError, source, exception.Message);
        }
    }

    private string? GetCachePath(TileSourceDefinition source, TileCoordinate tile)
    {
        if (_cacheRoot is null)
            return null;
        var sourceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.Id)));
        return Path.Combine(_cacheRoot, sourceKey,
            tile.Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tile.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tile.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".tile");
    }

    private async Task<byte[]?> TryReadCacheAsync(string path, CancellationToken cancellationToken)
    {
        var gate = _tileLocks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(path))
                return null;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > _maximumTileBytes)
            {
                File.Delete(path);
                return null;
            }
            return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task WriteCacheAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var gate = _tileLocks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static TileLoadResult Failure(TileLoadStatus status, TileSourceDefinition source, string error) =>
        new(status, null, null, source.Attribution, error);

    public void Dispose()
    {
        if (_ownsClient)
            _httpClient.Dispose();
        // SemaphoreSlim instances are intentionally left undisposed: an in-flight
        // LoadAsync may still be releasing one while the owning UI is shutting down.
    }
}
