using CaptMate.Core.Models;
using CaptMate.Core.Networking;
using CaptMate.Core.Parsing;

namespace CaptMate.Core.Diagnostics;

public sealed record NmeaSourceDiagnostics(
    string SourceId,
    long TotalLines,
    long ParsedLines,
    long MalformedLines,
    long ValidChecksums,
    long InvalidChecksums,
    long MissingChecksums,
    DateTimeOffset? FirstReceivedAt,
    DateTimeOffset? LastReceivedAt,
    DateTimeOffset? LastValidChecksumAt,
    IReadOnlyDictionary<string, long> FormatterCounts,
    bool IsStale);

public sealed record NmeaDiagnosticObservation(
    bool Parsed,
    NmeaChecksumStatus? ChecksumStatus,
    string? Formatter,
    string? Error);

/// <summary>
/// Thread-safe per-source NMEA health counters. It observes received lines without
/// changing or filtering the data path; callers remain responsible for deciding
/// whether a sentence is safe to use.
/// </summary>
public sealed class NmeaDiagnostics
{
    private sealed class SourceCounters
    {
        public long TotalLines;
        public long ParsedLines;
        public long MalformedLines;
        public long ValidChecksums;
        public long InvalidChecksums;
        public long MissingChecksums;
        public DateTimeOffset? FirstReceivedAt;
        public DateTimeOffset? LastReceivedAt;
        public DateTimeOffset? LastValidChecksumAt;
        public readonly Dictionary<string, long> FormatterCounts = new(StringComparer.Ordinal);
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, SourceCounters> _sources = new(StringComparer.Ordinal);

    public NmeaDiagnosticObservation Observe(NmeaReceivedLine received)
    {
        ArgumentNullException.ThrowIfNull(received);
        ArgumentException.ThrowIfNullOrWhiteSpace(received.SourceId);

        var parsed = Nmea0183Parser.TryParse(
            received.Line, out var sentence, out var error,
            received.SourceId, received.ReceivedAt);

        lock (_gate)
        {
            if (!_sources.TryGetValue(received.SourceId, out var counters))
            {
                counters = new SourceCounters();
                _sources.Add(received.SourceId, counters);
            }

            counters.TotalLines++;
            counters.FirstReceivedAt ??= received.ReceivedAt;
            if (counters.LastReceivedAt is null || received.ReceivedAt > counters.LastReceivedAt)
                counters.LastReceivedAt = received.ReceivedAt;

            if (!parsed || sentence is null)
            {
                counters.MalformedLines++;
                return new NmeaDiagnosticObservation(false, null, null, error);
            }

            counters.ParsedLines++;
            counters.FormatterCounts.TryGetValue(sentence.Formatter, out var count);
            counters.FormatterCounts[sentence.Formatter] = count + 1;

            switch (sentence.ChecksumStatus)
            {
                case NmeaChecksumStatus.Valid:
                    counters.ValidChecksums++;
                    if (counters.LastValidChecksumAt is null ||
                        received.ReceivedAt > counters.LastValidChecksumAt)
                        counters.LastValidChecksumAt = received.ReceivedAt;
                    break;
                case NmeaChecksumStatus.Invalid:
                    counters.InvalidChecksums++;
                    break;
                case NmeaChecksumStatus.NotPresent:
                    counters.MissingChecksums++;
                    break;
            }

            return new NmeaDiagnosticObservation(
                true, sentence.ChecksumStatus, sentence.Formatter, null);
        }
    }

    public IReadOnlyList<NmeaSourceDiagnostics> GetSnapshot(
        DateTimeOffset now,
        TimeSpan staleAfter)
    {
        if (staleAfter < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(staleAfter));

        lock (_gate)
        {
            return _sources.Select(pair =>
            {
                var c = pair.Value;
                var formatterCounts = new Dictionary<string, long>(c.FormatterCounts, StringComparer.Ordinal);
                var stale = c.LastReceivedAt is null || now - c.LastReceivedAt > staleAfter;

                return new NmeaSourceDiagnostics(
                    pair.Key, c.TotalLines, c.ParsedLines, c.MalformedLines,
                    c.ValidChecksums, c.InvalidChecksums, c.MissingChecksums,
                    c.FirstReceivedAt, c.LastReceivedAt, c.LastValidChecksumAt,
                    formatterCounts, stale);
            }).OrderBy(item => item.SourceId, StringComparer.Ordinal).ToArray();
        }
    }

    public bool TryGetSnapshot(
        string sourceId,
        DateTimeOffset now,
        TimeSpan staleAfter,
        out NmeaSourceDiagnostics? snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        var item = GetSnapshot(now, staleAfter).FirstOrDefault(x =>
            string.Equals(x.SourceId, sourceId, StringComparison.Ordinal));
        snapshot = item;
        return item is not null;
    }
}
