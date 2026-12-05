using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringSessionStoreTests
{
    [Fact]
    public async Task PersistsAndRestoresSessionPhaseHistory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-mooring-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "sessions.db");
        try
        {
            var store = new MooringSessionStore(path);
            await store.InitializeAsync();
            var started = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
            var machine = new MooringStateMachine(started);
            await store.AppendEventAsync(Assert.Single(machine.History));

            machine.TransitionTo(MooringPhase.Approach, started.AddMinutes(1));
            await store.AppendEventAsync(machine.History[^1]);
            machine.TransitionTo(MooringPhase.Manoeuvring, started.AddMinutes(2));
            await store.AppendEventAsync(machine.History[^1]);
            machine.TransitionTo(MooringPhase.Alongside, started.AddMinutes(3), "Lines made fast");
            await store.AppendEventAsync(machine.History[^1]);

            var summary = Assert.IsType<MooringSessionSummary>(await store.GetLatestSessionAsync());
            Assert.Equal(machine.SessionId, summary.SessionId);
            Assert.Equal(MooringPhase.Alongside, summary.CurrentPhase);
            Assert.Equal(started, summary.StartedAt);

            var history = await store.GetHistoryAsync(machine.SessionId);
            Assert.Equal(4, history.Count);
            Assert.Equal("Lines made fast", history[^1].Note);

            var restored = MooringStateMachine.Restore(history);
            Assert.Equal(machine.SessionId, restored.SessionId);
            Assert.Equal(MooringPhase.Alongside, restored.CurrentPhase);
            Assert.Equal(history, restored.History);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ListsRecentSessionsNewestFirstAndHonoursLimit()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-mooring-{Guid.NewGuid():N}");
        try
        {
            var store = new MooringSessionStore(Path.Combine(directory, "sessions.db"));
            await store.InitializeAsync();
            var started = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
            var older = new MooringStateMachine(started);
            await store.AppendEventAsync(Assert.Single(older.History));
            var newer = new MooringStateMachine(started.AddMinutes(5));
            await store.AppendEventAsync(Assert.Single(newer.History));

            var sessions = await store.GetSessionsAsync();
            Assert.Equal(2, sessions.Count);
            Assert.Equal(newer.SessionId, sessions[0].SessionId);
            Assert.Equal(older.SessionId, sessions[1].SessionId);
            Assert.Contains(MooringPhase.Preparation.ToString(), sessions[0].DisplayName);
            Assert.Single(await store.GetSessionsAsync(limit: 1));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsInvalidSessionListLimit()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-mooring-{Guid.NewGuid():N}");
        try
        {
            var store = new MooringSessionStore(Path.Combine(directory, "sessions.db"));
            await store.InitializeAsync();
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.GetSessionsAsync(0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.GetSessionsAsync(1001));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsDiscontinuousAndIllegalEventsWithoutPersistingThem()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-mooring-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "sessions.db");
        try
        {
            var store = new MooringSessionStore(path);
            await store.InitializeAsync();
            var started = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
            var machine = new MooringStateMachine(started);
            await store.AppendEventAsync(Assert.Single(machine.History));

            var illegal = new MooringPhaseEvent(
                machine.SessionId, MooringPhase.Preparation, MooringPhase.Alongside,
                started.AddMinutes(1), null);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendEventAsync(illegal));

            var disconnected = new MooringPhaseEvent(
                machine.SessionId, MooringPhase.Approach, MooringPhase.Manoeuvring,
                started.AddMinutes(2), null);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendEventAsync(disconnected));

            Assert.Single(await store.GetHistoryAsync(machine.SessionId));
            var summary = await store.GetLatestSessionAsync();
            Assert.NotNull(summary);
            Assert.Equal(MooringPhase.Preparation, summary.CurrentPhase);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RestoreRejectsMixedOrDiscontinuousSessionHistory()
    {
        var started = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var sessionId = Guid.NewGuid();
        var history = new[]
        {
            new MooringPhaseEvent(sessionId, MooringPhase.Preparation, MooringPhase.Preparation, started, null),
            new MooringPhaseEvent(sessionId, MooringPhase.Approach, MooringPhase.Manoeuvring, started.AddMinutes(1), null)
        };

        Assert.Throws<InvalidDataException>(() => MooringStateMachine.Restore(history));
    }
}
