using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringStateMachineTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartsInPreparationAndRecordsSessionCreation()
    {
        var machine = new MooringStateMachine(Start);

        Assert.Equal(MooringPhase.Preparation, machine.CurrentPhase);
        var created = Assert.Single(machine.History);
        Assert.Equal(MooringPhase.Preparation, created.From);
        Assert.Equal(MooringPhase.Preparation, created.To);
        Assert.Equal(Start, created.Timestamp);
        Assert.Equal(machine.SessionId, created.SessionId);
    }

    [Fact]
    public void RecordsCompleteMooringAndDepartureWorkflow()
    {
        var machine = new MooringStateMachine(Start);
        machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(1));
        machine.TransitionTo(MooringPhase.Manoeuvring, Start.AddMinutes(2));
        machine.TransitionTo(MooringPhase.Alongside, Start.AddMinutes(3), "Lines made fast");
        machine.TransitionTo(MooringPhase.Departing, Start.AddHours(1));
        var completed = machine.TransitionTo(MooringPhase.Completed, Start.AddHours(1).AddMinutes(5));

        Assert.Equal(MooringPhase.Completed, machine.CurrentPhase);
        Assert.Equal(6, machine.History.Count);
        Assert.Equal(MooringPhase.Departing, completed.From);
        Assert.Equal(MooringPhase.Completed, completed.To);
        Assert.Equal("Lines made fast", machine.History[3].Note);
        Assert.All(machine.History, item => Assert.Equal(machine.SessionId, item.SessionId));
    }

    [Theory]
    [InlineData(MooringPhase.Preparation, MooringPhase.Alongside)]
    [InlineData(MooringPhase.Approach, MooringPhase.Departing)]
    [InlineData(MooringPhase.Manoeuvring, MooringPhase.Completed)]
    [InlineData(MooringPhase.Completed, MooringPhase.Preparation)]
    public void RejectsIllegalTransitions(MooringPhase initial, MooringPhase next)
    {
        var machine = new MooringStateMachine(Start);
        if (initial != MooringPhase.Preparation)
        {
            machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(1));
            if (initial is MooringPhase.Manoeuvring or MooringPhase.Alongside or MooringPhase.Departing or MooringPhase.Completed)
                machine.TransitionTo(MooringPhase.Manoeuvring, Start.AddMinutes(2));
            if (initial is MooringPhase.Alongside or MooringPhase.Departing or MooringPhase.Completed)
                machine.TransitionTo(MooringPhase.Alongside, Start.AddMinutes(3));
            if (initial is MooringPhase.Departing or MooringPhase.Completed)
                machine.TransitionTo(MooringPhase.Departing, Start.AddMinutes(4));
            if (initial == MooringPhase.Completed)
                machine.TransitionTo(MooringPhase.Completed, Start.AddMinutes(5));
        }

        var historyCount = machine.History.Count;
        Assert.Throws<InvalidOperationException>(() =>
            machine.TransitionTo(next, Start.AddHours(2)));
        Assert.Equal(historyCount, machine.History.Count);
        Assert.Equal(initial, machine.CurrentPhase);
    }

    [Fact]
    public void AllowsReturningToEarlierOperationalPhaseWhenApproachIsAborted()
    {
        var machine = new MooringStateMachine(Start);
        machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(1));
        machine.TransitionTo(MooringPhase.Manoeuvring, Start.AddMinutes(2));
        var entry = machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(3), "Abort approach");

        Assert.Equal(MooringPhase.Approach, machine.CurrentPhase);
        Assert.Equal("Abort approach", entry.Note);
    }

    [Fact]
    public void RestoringDurableSnapshotRollsBackAnUncommittedTransition()
    {
        var machine = new MooringStateMachine(Start);
        machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(1));
        var durableSnapshot = machine.History;

        machine.TransitionTo(MooringPhase.Manoeuvring, Start.AddMinutes(2));
        Assert.Equal(MooringPhase.Manoeuvring, machine.CurrentPhase);

        var restored = MooringStateMachine.Restore(durableSnapshot);
        Assert.Equal(machine.SessionId, restored.SessionId);
        Assert.Equal(MooringPhase.Approach, restored.CurrentPhase);
        Assert.Equal(durableSnapshot, restored.History);
    }

    [Fact]
    public void RejectsOutOfOrderTimestampsWithoutChangingState()
    {
        var machine = new MooringStateMachine(Start);
        machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(2));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            machine.TransitionTo(MooringPhase.Manoeuvring, Start.AddMinutes(1)));
        Assert.Equal(MooringPhase.Approach, machine.CurrentPhase);
        Assert.Equal(2, machine.History.Count);
    }

    [Fact]
    public void HistoryIsReadOnlyAndNotesAreNormalized()
    {
        var machine = new MooringStateMachine(Start);
        var entry = machine.TransitionTo(MooringPhase.Approach, Start.AddMinutes(1), "  Pilot on board  ");

        Assert.Equal("Pilot on board", entry.Note);
        Assert.IsAssignableFrom<IReadOnlyList<MooringPhaseEvent>>(machine.History);
    }
}
