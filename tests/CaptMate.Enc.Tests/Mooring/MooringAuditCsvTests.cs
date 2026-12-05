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
        Assert.Contains("\"Pilot said \"\"slow, hold\"\"\nconfirm.\"", csv);
    }

    [Fact]
    public void ExportsCombinedPhaseSensorAndIntegrityReport()
    {
        var sessionId = Guid.NewGuid();
        var timestamp = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var history = new[]
        {
            new MooringPhaseEvent(sessionId, MooringPhase.Preparation, MooringPhase.Preparation,
                timestamp, "Session created, operator confirmed.")
        };
        var reading = new MooringSensorReading(25.1, timestamp, "nmea-primary", CaptMate.Core.Models.DataQuality.Valid);
        var sample = new MooringSensorTraceSample(sessionId, timestamp, "nmea-primary",
            reading, new MooringSensorReading(55.2, timestamp, "nmea-primary", CaptMate.Core.Models.DataQuality.Valid),
            new MooringSensorReading(90, timestamp, "nmea-primary", CaptMate.Core.Models.DataQuality.Valid),
            new MooringSensorReading(0.2, timestamp, "nmea-primary", CaptMate.Core.Models.DataQuality.Valid),
            new MooringSensorReading(180, timestamp, "nmea-primary", CaptMate.Core.Models.DataQuality.Valid),
            new MooringSensorReading(null, null, null, null));
        var summary = new MooringSensorTraceSummary(sessionId, 1, timestamp, timestamp,
            1, 0, 0, 0, 0, 0,
            new Dictionary<string, int> { ["Position"] = 0, ["Heading"] = 0, ["SOG"] = 0, ["COG"] = 0 });

        var csv = MooringAuditCsv.ExportFullReport(sessionId, history, new[] { sample }, summary);

        Assert.Contains("RecordType,SessionId,Sequence,Timestamp", csv);
        Assert.Contains("PHASE_EVENT", csv);
        Assert.Contains("SENSOR_READING", csv);
        Assert.Contains("INTEGRITY", csv);
        Assert.Contains("nmea-primary", csv);
        Assert.Contains("Missing:Position", csv);
        Assert.Contains("\"Session created, operator confirmed.\"", csv);
    }

    [Fact]
    public void RejectsCombinedReportWhenSensorSummaryCountDoesNotMatch()
    {
        var sessionId = Guid.NewGuid();
        var summary = new MooringSensorTraceSummary(sessionId, 1, null, null,
            0, 0, 0, 0, 0, 0, new Dictionary<string, int>());
        Assert.Throws<ArgumentException>(() => MooringAuditCsv.ExportFullReport(
            sessionId, Array.Empty<MooringPhaseEvent>(),
            Array.Empty<MooringSensorTraceSample>(), summary));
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
