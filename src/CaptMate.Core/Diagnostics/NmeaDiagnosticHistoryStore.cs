using System.Text.Json;

namespace CaptMate.Core.Diagnostics;

/// <summary>
/// Append-only JSONL history for periodic NMEA source-health snapshots.
/// The store records diagnostics only; it never modifies navigation input.
/// </summary>
public sealed class NmeaDiagnosticHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public NmeaDiagnosticHistoryStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task AppendAsync(
        IEnumerable<NmeaSourceDiagnostics> snapshots,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var entries = snapshots.Select(snapshot =>
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.SourceId);
            return new NmeaDiagnosticHistoryEntry(recordedAt, snapshot);
        }).ToArray();

        if (entries.Length == 0) return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write,
                FileShare.Read, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(JsonSerializer.Serialize(entry, JsonOptions).AsMemory(),
                    cancellationToken).ConfigureAwait(false);
            }
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<NmeaDiagnosticHistoryEntry>> ReadAllAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
                return Array.Empty<NmeaDiagnosticHistoryEntry>();

            var entries = new List<NmeaDiagnosticHistoryEntry>();
            using var reader = new StreamReader(new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan));
            var lineNumber = 0;
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    throw new InvalidDataException($"NMEA diagnostic history line {lineNumber} is empty.");

                NmeaDiagnosticHistoryEntry? entry;
                try
                {
                    entry = JsonSerializer.Deserialize<NmeaDiagnosticHistoryEntry>(line, JsonOptions);
                }
                catch (JsonException exception)
                {
                    throw new InvalidDataException($"NMEA diagnostic history line {lineNumber} is invalid JSON.", exception);
                }

                if (entry?.Snapshot is null || string.IsNullOrWhiteSpace(entry.Snapshot.SourceId))
                    throw new InvalidDataException($"NMEA diagnostic history line {lineNumber} is missing required fields.");
                entries.Add(entry);
            }

            return entries;
        }
        finally
        {
            _gate.Release();
        }
    }
}

public sealed record NmeaDiagnosticHistoryEntry(
    DateTimeOffset RecordedAt,
    NmeaSourceDiagnostics Snapshot);
