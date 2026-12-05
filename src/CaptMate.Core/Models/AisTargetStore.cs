using CaptMate.Core.Parsing;

namespace CaptMate.Core.Models;

/// <summary>
/// Thread-safe in-memory aggregation of AIS dynamic reports and static vessel data.
/// Static and dynamic timestamps are tracked independently so one stream cannot
/// erase or block updates from the other.
/// </summary>
public sealed class AisTargetStore
{
    private sealed class Entry
    {
        public required AisTarget Target { get; set; }
        public DateTimeOffset? LastDynamicAt { get; set; }
        public DateTimeOffset? LastStaticAt { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<uint, Entry> _targets = new();

    /// <summary>
    /// Applies a supported AIS message. Returns false for unsupported message types,
    /// invalid MMSIs, or reports older than the latest report of the same category.
    /// </summary>
    public bool Apply(AisDecodedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Mmsi is 0 or > 999999999) return false;

        var isDynamic = message.MessageType is 1 or 2 or 3 or 4 or 9 or 11 or 18 or 19 or 21;
        var isStatic = message.MessageType is 5 or 19 or 21 or 24;
        if (!isDynamic && !isStatic) return false;

        lock (_gate)
        {
            if (!_targets.TryGetValue(message.Mmsi, out var entry))
            {
                entry = new Entry
                {
                    Target = new AisTarget
                    {
                        Mmsi = message.Mmsi,
                        LastReceivedAt = message.ReceivedAt
                    }
                };
                _targets.Add(message.Mmsi, entry);
            }

            var applied = false;
            if (isDynamic &&
                (entry.LastDynamicAt is null || message.ReceivedAt >= entry.LastDynamicAt.Value))
            {
                var target = entry.Target;
                entry.Target = target with
                {
                    NavigationStatus = message.NavigationStatus ?? target.NavigationStatus,
                    LatitudeDegrees = MakeValue(message.LatitudeDegrees, message, target.LatitudeDegrees),
                    LongitudeDegrees = MakeValue(message.LongitudeDegrees, message, target.LongitudeDegrees),
                    CourseOverGroundDegrees = MakeValue(message.CourseOverGroundDegrees, message, target.CourseOverGroundDegrees),
                    SpeedOverGroundKnots = MakeValue(message.SpeedOverGroundKnots, message, target.SpeedOverGroundKnots),
                    HeadingDegrees = MakeValue(message.HeadingDegrees, message, target.HeadingDegrees),
                    LastReceivedAt = Max(target.LastReceivedAt, message.ReceivedAt)
                };
                entry.LastDynamicAt = message.ReceivedAt;
                applied = true;
            }

            if (isStatic &&
                (entry.LastStaticAt is null || message.ReceivedAt >= entry.LastStaticAt.Value))
            {
                var target = entry.Target;
                entry.Target = target with
                {
                    Name = NonBlank(message.Name) ?? target.Name,
                    CallSign = NonBlank(message.CallSign) ?? target.CallSign,
                    ShipType = message.ShipType ?? target.ShipType,
                    LastReceivedAt = Max(target.LastReceivedAt, message.ReceivedAt)
                };
                entry.LastStaticAt = message.ReceivedAt;
                applied = true;
            }

            return applied;
        }
    }

    public bool TryGet(uint mmsi, out AisTarget? target)
    {
        lock (_gate)
        {
            if (_targets.TryGetValue(mmsi, out var entry))
            {
                target = entry.Target;
                return true;
            }

            target = null;
            return false;
        }
    }

    /// <summary>Returns a stable copy of the current target list.</summary>
    public IReadOnlyList<AisTarget> GetSnapshot()
    {
        lock (_gate)
            return _targets.Values.Select(entry => entry.Target).ToArray();
    }

    /// <summary>Removes targets whose most recent supported report is older than the supplied age.</summary>
    public int RemoveStale(DateTimeOffset now, TimeSpan maximumAge)
    {
        if (maximumAge < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumAge));

        lock (_gate)
        {
            var staleIds = _targets
                .Where(pair => now - pair.Value.Target.LastReceivedAt > maximumAge)
                .Select(pair => pair.Key)
                .ToArray();

            foreach (var mmsi in staleIds)
                _targets.Remove(mmsi);

            return staleIds.Length;
        }
    }

    private static DataValue<double>? MakeValue(double? value, AisDecodedMessage message, DataValue<double>? previous) =>
        value is { } actual
            ? new DataValue<double>(actual, message.ReceivedAt, message.SourceId)
            : previous;

    private static DateTimeOffset Max(DateTimeOffset left, DateTimeOffset right) =>
        left >= right ? left : right;

    private static string? NonBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
