using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringAuditCsvTests
{
    [Fact]
    public void ExportsSessionEventsWithQuotedNotesAndStableSequence()
    {
        var sessionId = Guid.NewGuid();
        var history = new[]
        {
            new MooringPhaseEvent(sessionId, MooringPhase.Preparation, MooringPhase.Preparation,
                new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero), "Session created."),
            new MooringPhaseEvent(sessionId, MooringPhase.Preparation, MooringPhase.Approach,
                new DateTimeOffset(2026, 12, 5, 12, 1, 0, TimeSpan.Zero), "Pilot said \"slow, hold\"\nconfirm.")
        };

        var csv = MooringAuditCsv.Export(sessionId, history);

        Assert.Contains("SessionId,Sequence,Timestamp,FromPhase,ToPhase,Note", csv);
        Assert.Contains("\"1\"", csv);
        Assert.Contains("\"2\"", csv);
        Assert.Contains("\"Pilot said \"\"slow, hold\""
            + "\nconfirm.\"", csv);
    }

    [Fact]
    public void RejectsEventsFromAnotherSession()
    {
        var sessionId = Guid.NewGuid();
        var otherSession = Guid.NewGuid();
        var history = new[]
        {
            new MooringPhaseEvent(otherSession, MooringPhase.Preparation, MooringPhase.Preparation,
                DateTimeOffset.UtcNow, null)
        };

        Assert.Throws<ArgumentException>(() => MooringAuditCsv.Export(sessionId, history));
    }

    [Fact]
    public void RejectsEmptySessionId()
    {
        Assert.Throws<ArgumentException>(() => MooringAuditCsv.Export(Guid.Empty,
            Array.Empty<MooringPhaseEvent>()));
    }
}
