using System.Text.Json;
using CaptMate.Core.Models;

namespace CaptMate.Core.Diagnostics;

/// <summary>
/// Append-only JSONL history of CPA advisory state transitions. This is an
/// operator audit aid and does not turn approximate CPA into a certified alarm.
/// </summary>
public sealed class CpaAlarmHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CpaAlarmHistoryStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task AppendAsync(
        CpaAlarmSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Validate(snapshot);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write,
                FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
            await writer.WriteLineAsync(JsonSerializer.Serialize(snapshot, JsonOptions).AsMemory(),
                cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CpaAlarmSnapshot>> ReadAllAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
                return Array.Empty<CpaAlarmSnapshot>();

            var entries = new List<CpaAlarmSnapshot>();
            using var reader = new StreamReader(new FileStream(_filePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan));
            var lineNumber = 0;
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    throw new InvalidDataException($"CPA alarm history line {lineNumber} is empty.");

                CpaAlarmSnapshot? snapshot;
                try
                {
                    snapshot = JsonSerializer.Deserialize<CpaAlarmSnapshot>(line, JsonOptions);
                }
                catch (JsonException exception)
                {
                    throw new InvalidDataException($"CPA alarm history line {lineNumber} is invalid JSON.", exception);
                }

                if (snapshot is null)
                    throw new InvalidDataException($"CPA alarm history line {lineNumber} is empty.");
                try
                {
                    Validate(snapshot);
                }
                catch (ArgumentException exception)
                {
                    throw new InvalidDataException($"CPA alarm history line {lineNumber} is invalid: {exception.Message}", exception);
                }
                entries.Add(snapshot);
            }

            return entries.AsReadOnly();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void Validate(CpaAlarmSnapshot snapshot)
    {
        if (snapshot.Mmsi is 0 or > 999999999)
            throw new ArgumentOutOfRangeException(nameof(snapshot), "CPA alarm MMSI must be a valid nine-digit identity.");
        if (!Enum.IsDefined(snapshot.State))
            throw new ArgumentOutOfRangeException(nameof(snapshot), "CPA alarm state is invalid.");
        if (snapshot.RaisedAt == default || snapshot.UpdatedAt < snapshot.RaisedAt)
            throw new ArgumentException("CPA alarm timestamps must be present and monotonic.", nameof(snapshot));
        if (snapshot.AcknowledgedAt is { } acknowledged && acknowledged < snapshot.RaisedAt)
            throw new ArgumentException("CPA alarm acknowledgement cannot precede its raised time.", nameof(snapshot));
        if (snapshot.ClosestPointOfApproachNauticalMiles is { } cpa &&
            (!double.IsFinite(cpa) || cpa < 0))
            throw new ArgumentOutOfRangeException(nameof(snapshot), "CPA distance must be finite and non-negative.");
        if (snapshot.TimeToCpaMinutes is { } tcpa &&
            (!double.IsFinite(tcpa) || tcpa < 0))
            throw new ArgumentOutOfRangeException(nameof(snapshot), "TCPA must be finite and non-negative.");
        if (snapshot.Detail?.Length > 1024)
            throw new ArgumentException("CPA alarm detail cannot exceed 1024 characters.", nameof(snapshot));
    }
}
