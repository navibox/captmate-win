namespace CaptMate.Core.Models;

public enum CpaAlarmState
{
    Warning,
    Acknowledged,
    Cleared,
    DataUnavailable
}

public sealed record CpaAlarmSnapshot(
    uint Mmsi,
    CpaAlarmState State,
    double? ClosestPointOfApproachNauticalMiles,
    double? TimeToCpaMinutes,
    DateTimeOffset UpdatedAt,
    DateTimeOffset RaisedAt,
    DateTimeOffset? AcknowledgedAt,
    string? Detail);

public sealed record CpaAlarmThresholds(
    double MinimumCpaNauticalMiles,
    TimeSpan WarningHorizon,
    TimeSpan MaximumDataAge)
{
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!double.IsFinite(MinimumCpaNauticalMiles) || MinimumCpaNauticalMiles <= 0)
            errors.Add("Minimum CPA threshold must be a finite positive distance.");
        if (WarningHorizon <= TimeSpan.Zero || WarningHorizon > TimeSpan.FromHours(6))
            errors.Add("CPA warning horizon must be within 0..6 hours.");
        if (MaximumDataAge <= TimeSpan.Zero)
            errors.Add("Maximum data age must be positive.");
        return errors;
    }
}

/// <summary>
/// Stateful CPA warning lifecycle with acknowledgement and explicit
/// unavailable-data status. This is an advisory aid, not a collision alarm system.
/// </summary>
public sealed class CpaAlarmMonitor
{
    private readonly object _gate = new();
    private readonly Dictionary<uint, CpaAlarmSnapshot> _alarms = new();
    private readonly CpaAlarmThresholds _thresholds;

    public CpaAlarmMonitor(CpaAlarmThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        var errors = thresholds.Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(thresholds));
        _thresholds = thresholds;
    }

    public IReadOnlyList<CpaAlarmSnapshot> Evaluate(
        VesselState ownShip,
        IEnumerable<AisTarget> targets,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(targets);
        lock (_gate)
        {
            var seenMmsi = new HashSet<uint>();
            foreach (var target in targets)
            {
                if (target is null || target.Mmsi is 0 or > 999999999) continue;
                seenMmsi.Add(target.Mmsi);
                var result = CpaCalculator.Calculate(ownShip, target, now, _thresholds.MaximumDataAge);
                _alarms.TryGetValue(target.Mmsi, out var previous);

                if (!result.IsAvailable)
                {
                    if (previous is not null && previous.State is CpaAlarmState.Warning or CpaAlarmState.Acknowledged)
                    {
                        _alarms[target.Mmsi] = previous with
                        {
                            State = CpaAlarmState.DataUnavailable,
                            UpdatedAt = now,
                            Detail = result.UnavailableReason
                        };
                    }
                    continue;
                }

                var isRisk = result.IsClosing &&
                    result.TimeToCpaMinutes is >= 0 &&
                    result.TimeToCpaMinutes <= _thresholds.WarningHorizon.TotalMinutes &&
                    result.ClosestPointOfApproachNauticalMiles <= _thresholds.MinimumCpaNauticalMiles;

                if (isRisk)
                {
                    var acknowledged = previous?.State == CpaAlarmState.Acknowledged;
                    var raisedAt = previous?.State is CpaAlarmState.Warning or CpaAlarmState.Acknowledged
                        ? previous.RaisedAt : now;
                    _alarms[target.Mmsi] = new CpaAlarmSnapshot(
                        target.Mmsi,
                        acknowledged ? CpaAlarmState.Acknowledged : CpaAlarmState.Warning,
                        result.ClosestPointOfApproachNauticalMiles,
                        result.TimeToCpaMinutes,
                        now,
                        raisedAt,
                        acknowledged ? previous!.AcknowledgedAt : null,
                        "Approximate CPA is inside the configured advisory threshold.");
                }
                else if (previous is not null && previous.State is CpaAlarmState.Warning or CpaAlarmState.Acknowledged or CpaAlarmState.DataUnavailable)
                {
                    _alarms[target.Mmsi] = previous with
                    {
                        State = CpaAlarmState.Cleared,
                        UpdatedAt = now,
                        ClosestPointOfApproachNauticalMiles = result.ClosestPointOfApproachNauticalMiles,
                        TimeToCpaMinutes = result.TimeToCpaMinutes,
                        Detail = "The current approximate CPA condition is outside the configured threshold."
                    };
                }
            }

            foreach (var alarm in _alarms.Values.ToArray())
            {
                if (seenMmsi.Contains(alarm.Mmsi) ||
                    alarm.State is not (CpaAlarmState.Warning or CpaAlarmState.Acknowledged))
                    continue;
                _alarms[alarm.Mmsi] = alarm with
                {
                    State = CpaAlarmState.DataUnavailable,
                    UpdatedAt = now,
                    Detail = "AIS target report expired from the active target store."
                };
            }

            return _alarms.Values.OrderBy(item => item.Mmsi).ToArray();
        }
    }

    public bool Acknowledge(uint mmsi, DateTimeOffset acknowledgedAt)
    {
        lock (_gate)
        {
            if (!_alarms.TryGetValue(mmsi, out var alarm) || alarm.State != CpaAlarmState.Warning)
                return false;
            _alarms[mmsi] = alarm with
            {
                State = CpaAlarmState.Acknowledged,
                AcknowledgedAt = acknowledgedAt,
                UpdatedAt = acknowledgedAt
            };
            return true;
        }
    }

    public IReadOnlyList<CpaAlarmSnapshot> GetSnapshot()
    {
        lock (_gate)
            return _alarms.Values.OrderBy(item => item.Mmsi).ToArray();
    }
}
