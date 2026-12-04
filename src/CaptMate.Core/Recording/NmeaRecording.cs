using System.Runtime.CompilerServices;
using System.Text.Json;
using CaptMate.Core.Networking;

namespace CaptMate.Core.Recording;

/// <summary>
/// Appends received NMEA lines as one JSON object per UTF-8 line.
/// Each record retains the original sentence, source, receive time and endpoint.
/// </summary>
public sealed class NmeaRecordingWriter : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public NmeaRecordingWriter(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read,
            bufferSize: 16 * 1024, options: FileOptions.Asynchronous | FileOptions.SequentialScan);
        _writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
    }

    public async Task WriteAsync(NmeaReceivedLine line, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(line.Line);
        ArgumentException.ThrowIfNullOrWhiteSpace(line.SourceId);
        ArgumentNullException.ThrowIfNull(line.RemoteEndpoint);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var json = JsonSerializer.Serialize(line, JsonOptions);
            await _writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;
            _disposed = true;
            await _writer.FlushAsync().ConfigureAwait(false);
            await _writer.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}

/// <summary>
/// Reads and replays JSON Lines recordings. A malformed or out-of-order record
/// is reported with its line number rather than silently skipped.
/// </summary>
public static class NmeaRecording
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async IAsyncEnumerable<NmeaReceivedLine> ReadAllAsync(
        string filePath,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var reader = new StreamReader(new FileStream(filePath, FileMode.Open, FileAccess.Read,
            FileShare.Read, bufferSize: 16 * 1024, options: FileOptions.Asynchronous | FileOptions.SequentialScan));
        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } json)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException($"Recording line {lineNumber} is empty.");

            NmeaReceivedLine? record;
            try
            {
                record = JsonSerializer.Deserialize<NmeaReceivedLine>(json, JsonOptions);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"Recording line {lineNumber} contains invalid JSON.", exception);
            }

            if (record is null || string.IsNullOrWhiteSpace(record.Line) ||
                string.IsNullOrWhiteSpace(record.SourceId) || record.RemoteEndpoint is null)
                throw new InvalidDataException($"Recording line {lineNumber} is missing required NMEA metadata.");

            yield return record;
        }
    }
}

/// <summary>
/// Replays recorded NMEA lines in their original receive-time order.
/// Speed 1.0 is real-time; 2.0 is twice as fast; 0.5 is half speed.
/// </summary>
public sealed class NmeaReplayPlayer
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public NmeaReplayPlayer(Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _delay = delay ?? Task.Delay;
    }

    public async Task<int> PlayAsync(
        string filePath,
        Func<NmeaReceivedLine, ValueTask> onLine,
        double speed = 1.0,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onLine);
        if (!double.IsFinite(speed) || speed <= 0)
            throw new ArgumentOutOfRangeException(nameof(speed), "Replay speed must be a finite value greater than zero.");

        var count = 0;
        DateTimeOffset? previous = null;
        await foreach (var line in NmeaRecording.ReadAllAsync(filePath, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (previous is { } last)
            {
                var elapsed = line.ReceivedAt - last;
                if (elapsed < TimeSpan.Zero)
                    throw new InvalidDataException($"Recording timestamps go backwards before record {count + 1}.");
                var scaledTicks = elapsed.Ticks / speed;
                if (scaledTicks > TimeSpan.MaxValue.Ticks)
                    throw new InvalidDataException("Replay delay exceeds the supported time range.");
                if (scaledTicks > 0)
                    await _delay(TimeSpan.FromTicks((long)scaledTicks), cancellationToken).ConfigureAwait(false);
            }

            await onLine(line).ConfigureAwait(false);
            previous = line.ReceivedAt;
            count++;
        }

        return count;
    }
}
