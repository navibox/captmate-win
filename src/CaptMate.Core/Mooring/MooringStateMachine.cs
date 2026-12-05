namespace CaptMate.Core.Mooring;

/// <summary>Operator-facing phase of a mooring operation.</summary>
public enum MooringPhase
{
    Preparation,
    Approach,
    Manoeuvring,
    Alongside,
    Departing,
    Completed
}

/// <summary>A timestamped, auditable phase change in a mooring session.</summary>
public sealed record MooringPhaseEvent(
    Guid SessionId,
    MooringPhase From,
    MooringPhase To,
    DateTimeOffset Timestamp,
    string? Note);

/// <summary>
/// In-memory mooring workflow state machine. It records operator phase changes;
/// it does not infer that a vessel is physically secured or safe to depart.
/// </summary>
public sealed class MooringStateMachine
{
    private readonly object _gate = new();
    private readonly List<MooringPhaseEvent> _history = new();
    private DateTimeOffset _lastTimestamp;

    public MooringStateMachine(DateTimeOffset startedAt, Guid? sessionId = null)
    {
        SessionId = sessionId ?? Guid.NewGuid();
        CurrentPhase = MooringPhase.Preparation;
        _lastTimestamp = startedAt;
        _history.Add(new MooringPhaseEvent(
            SessionId, MooringPhase.Preparation, MooringPhase.Preparation,
            startedAt, "Mooring session created."));
    }

    public Guid SessionId { get; }

    public MooringPhase CurrentPhase { get; private set; }

    /// <summary>Returns a stable snapshot; callers cannot mutate the internal event log.</summary>
    public IReadOnlyList<MooringPhaseEvent> History
    {
        get
        {
            lock (_gate)
                return Array.AsReadOnly(_history.ToArray());
        }
    }

    public MooringPhaseEvent TransitionTo(
        MooringPhase next,
        DateTimeOffset timestamp,
        string? note = null)
    {
        lock (_gate)
        {
            if (timestamp < _lastTimestamp)
                throw new ArgumentOutOfRangeException(nameof(timestamp),
                    "Mooring phase timestamps must be monotonic.");

            if (!IsAllowed(CurrentPhase, next))
                throw new InvalidOperationException(
                    $"Transition from {CurrentPhase} to {next} is not permitted.");

            var previous = CurrentPhase;
            var entry = new MooringPhaseEvent(
                SessionId, previous, next, timestamp, NormalizeNote(note));

            CurrentPhase = next;
            _lastTimestamp = timestamp;
            _history.Add(entry);
            return entry;
        }
    }

    public static MooringStateMachine Restore(IReadOnlyList<MooringPhaseEvent> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count == 0)
            throw new ArgumentException("A mooring session history cannot be empty.", nameof(history));

        var first = history[0];
        if (first.SessionId == Guid.Empty ||
            first.From != MooringPhase.Preparation ||
            first.To != MooringPhase.Preparation)
            throw new InvalidDataException("Mooring session history must begin with a valid preparation event.");

        var machine = new MooringStateMachine(first.Timestamp, first.SessionId);
        for (var index = 1; index < history.Count; index++)
        {
            var entry = history[index];
            if (entry.SessionId != first.SessionId)
                throw new InvalidDataException("Mooring session history contains mixed session IDs.");
            if (entry.From != machine.CurrentPhase)
                throw new InvalidDataException("Mooring session history contains a discontinuous phase transition.");

            machine.TransitionTo(entry.To, entry.Timestamp, entry.Note);
        }
        return machine;
    }

    internal static bool IsAllowed(MooringPhase current, MooringPhase next) =>
        (current, next) switch
        {
            (MooringPhase.Preparation, MooringPhase.Approach) => true,
            (MooringPhase.Approach, MooringPhase.Manoeuvring) => true,
            (MooringPhase.Approach, MooringPhase.Preparation) => true,
            (MooringPhase.Manoeuvring, MooringPhase.Alongside) => true,
            (MooringPhase.Manoeuvring, MooringPhase.Approach) => true,
            (MooringPhase.Alongside, MooringPhase.Departing) => true,
            (MooringPhase.Alongside, MooringPhase.Manoeuvring) => true,
            (MooringPhase.Departing, MooringPhase.Completed) => true,
            (MooringPhase.Departing, MooringPhase.Alongside) => true,
            _ => false
        };

    private static string? NormalizeNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();
}
