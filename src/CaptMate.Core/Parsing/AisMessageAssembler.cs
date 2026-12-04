using System.Globalization;
using CaptMate.Core.Models;

namespace CaptMate.Core.Parsing;

/// <summary>
/// Reassembles AIS VDM/VDO payloads. Assemblies are isolated by source, sentence
/// formatter, radio channel and sequential message ID.
/// </summary>
public sealed class AisMessageAssembler
{
    private readonly object _gate = new();
    private readonly Dictionary<AssemblyKey, PendingAssembly> _pending = new();
    private readonly TimeSpan _maximumAge;

    public AisMessageAssembler(TimeSpan? maximumAge = null)
    {
        _maximumAge = maximumAge ?? TimeSpan.FromSeconds(10);
        if (_maximumAge <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumAge));
    }

    public bool TryAdd(
        NmeaSentence sentence,
        out AisAssembledMessage? message,
        out string? error,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        message = null;
        error = null;

        if (sentence.Formatter is not ("VDM" or "VDO"))
            return Fail("Only AIS VDM and VDO sentences can be assembled.", out error);
        if (sentence.ChecksumStatus == NmeaChecksumStatus.Invalid)
            return Fail("AIS sentence has an invalid checksum.", out error);
        if (sentence.Fields.Count < 6)
            return Fail("AIS sentence must contain six payload fields.", out error);

        if (!int.TryParse(sentence.Fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var total) ||
            !int.TryParse(sentence.Fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
            total is < 1 or > 9 || number < 1 || number > total)
            return Fail("AIS fragment count or fragment number is invalid.", out error);

        var sequenceId = sentence.Fields[2];
        var channel = sentence.Fields[3];
        var payload = sentence.Fields[4];
        if (string.IsNullOrEmpty(payload) || payload.Any(c => !IsArmoredCharacter(c)))
            return Fail("AIS payload contains an invalid six-bit armored character.", out error);

        if (!int.TryParse(sentence.Fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out var fillBits) ||
            fillBits is < 0 or > 5 || (number < total && fillBits != 0))
            return Fail("AIS fill-bit count is invalid.", out error);

        var timestamp = now ?? sentence.ReceivedAt;
        var key = new AssemblyKey(sentence.SourceId, sentence.Formatter, sequenceId, channel);

        lock (_gate)
        {
            RemoveExpired(timestamp);

            if (total == 1)
            {
                if (number != 1)
                    return Fail("A single-fragment AIS message must be fragment 1.", out error);

                message = new AisAssembledMessage(
                    sentence.Formatter, payload, fillBits, sentence.SourceId,
                    channel, sentence.ReceivedAt);
                return true;
            }

            if (number == 1)
            {
                _pending[key] = new PendingAssembly(total, timestamp, sentence.ReceivedAt);
            }
            else if (!_pending.TryGetValue(key, out var pending))
            {
                return Fail("AIS continuation fragment arrived without a matching first fragment.", out error);
            }

            var current = _pending[key];
            if (current.TotalFragments != total)
            {
                _pending.Remove(key);
                return Fail("AIS fragment count changed during assembly.", out error);
            }

            if (current.Fragments[number - 1] is not null)
            {
                _pending.Remove(key);
                return Fail("Duplicate AIS fragment detected; pending assembly was discarded.", out error);
            }

            current.Fragments[number - 1] = payload;
            current.LastReceivedAt = sentence.ReceivedAt;

            if (number == total)
                current.FillBits = fillBits;

            if (current.Fragments.Any(fragment => fragment is null))
                return false;

            var combined = string.Concat(current.Fragments);
            _pending.Remove(key);
            message = new AisAssembledMessage(
                sentence.Formatter, combined, current.FillBits, sentence.SourceId,
                channel, current.LastReceivedAt);
            return true;
        }
    }

    public int ClearExpired(DateTimeOffset now)
    {
        lock (_gate)
            return RemoveExpired(now);
    }

    private int RemoveExpired(DateTimeOffset now)
    {
        var expired = _pending
            .Where(pair => now - pair.Value.StartedAt > _maximumAge)
            .Select(pair => pair.Key)
            .ToArray();

        foreach (var key in expired)
            _pending.Remove(key);

        return expired.Length;
    }

    private static bool IsArmoredCharacter(char value) =>
        value is >= (char)48 and <= (char)87 or >= (char)96 and <= (char)119;

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }

    private readonly record struct AssemblyKey(
        string SourceId, string Formatter, string SequenceId, string Channel);

    private sealed class PendingAssembly
    {
        public PendingAssembly(int totalFragments, DateTimeOffset startedAt, DateTimeOffset lastReceivedAt)
        {
            TotalFragments = totalFragments;
            StartedAt = startedAt;
            LastReceivedAt = lastReceivedAt;
            Fragments = new string?[totalFragments];
        }

        public int TotalFragments { get; }
        public DateTimeOffset StartedAt { get; }
        public DateTimeOffset LastReceivedAt { get; set; }
        public string?[] Fragments { get; }
        public int FillBits { get; set; }
    }
}

public sealed record AisAssembledMessage(
    string Formatter,
    string Payload,
    int FillBits,
    string SourceId,
    string Channel,
    DateTimeOffset ReceivedAt);
