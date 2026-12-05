using CaptMate.Core.Models;
using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringSensorTraceStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PersistsSensorSamplesAndReportsCompletenessAndProvenance()
    {
        var path = DatabasePath();
        try
        {
            var sessionId = await CreateSessionAsync(path);
            var store = new MooringSensorTraceStore(path);
            await store.InitializeAsync();
            await store.AppendAsync(CreateSample(sessionId, Start, "gps-a"));
            await store.AppendAsync(CreateSample(sessionId, Start.AddSeconds(1), "gps-a") with
            {
                HeadingTrue = Reading(91, Start.AddSeconds(1), "heading-b", DataQuality.Estimated)
            });

            var samples = await store.GetSamplesAsync(sessionId);
            var summary = await store.GetSummaryAsync(sessionId);

            Assert.Equal(2, samples.Count);
            Assert.Equal("gps-a", samples[0].Latitude.SourceId);
            Assert.Equal(2, summary.SampleCount);
            Assert.Equal(1, summary.CompleteRequiredSamples);
            Assert.Equal(1, summary.EstimatedRequiredSamples);
            Assert.Equal(0, summary.IncompleteRequiredSamples);
            Assert.Equal(1, summary.MixedSourceSamples);
            Assert.Equal(Start, summary.FirstSampleAt);
            Assert.Equal(Start.AddSeconds(1), summary.LastSampleAt);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task ReportsMissingRequiredSensorsWithoutInventingValues()
    {
        var path = DatabasePath();
        try
        {
            var sessionId = await CreateSessionAsync(path);
            var store = new MooringSensorTraceStore(path);
            await store.InitializeAsync();
            var sample = CreateSample(sessionId, Start, "nmea-1") with
            {
                CourseOverGround = new MooringSensorReading(null, null, null, null)
            };
            await store.AppendAsync(sample);

            var summary = await store.GetSummaryAsync(sessionId);

            Assert.Equal(0, summary.CompleteRequiredSamples);
            Assert.Equal(1, summary.IncompleteRequiredSamples);
            Assert.Equal(1, summary.MissingBySensor["COG"]);
            Assert.Equal(0, summary.MissingBySensor["Position"]);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void ExportsTraceCsvWithEscapedSourceAndMissingSensorFields()
    {
        var sample = CreateSample(Guid.NewGuid(), Start, "gps, primary") with
        {
            RateOfTurn = new MooringSensorReading(null, null, null, null)
        };

        var csv = MooringSensorTraceCsv.Export(new[] { sample });

        Assert.Contains("\"gps, primary\"", csv);
        Assert.Contains("RateOfTurnDegreesPerMinute,,,,", csv);
        Assert.Contains("Latitude,25.1", csv);
    }

    [Fact]
    public async Task ReportsRequiredReadingsThatWereAlreadyStaleWhenRecorded()
    {
        var path = DatabasePath();
        try
        {
            var sessionId = await CreateSessionAsync(path);
            var store = new MooringSensorTraceStore(path);
            await store.InitializeAsync();
            await store.AppendAsync(CreateSample(sessionId, Start, "nmea-1") with { RecordedAt = Start.AddSeconds(10) });

            var summary = await store.GetSummaryAsync(sessionId, TimeSpan.FromSeconds(3));

            Assert.Equal(0, summary.CompleteRequiredSamples);
            Assert.Equal(1, summary.StaleRequiredSamples);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task RejectsOutOfOrderSensorSamples()
    {
        var path = DatabasePath();
        try
        {
            var sessionId = await CreateSessionAsync(path);
            var store = new MooringSensorTraceStore(path);
            await store.InitializeAsync();
            await store.AppendAsync(CreateSample(sessionId, Start.AddSeconds(2), "nmea-1"));

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                store.AppendAsync(CreateSample(sessionId, Start.AddSeconds(1), "nmea-1")));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task RejectsTraceWithoutAValidSession()
    {
        var path = DatabasePath();
        try
        {
            var sessions = new MooringSessionStore(path);
            await sessions.InitializeAsync();
            var store = new MooringSensorTraceStore(path);
            await store.InitializeAsync();

            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                store.AppendAsync(CreateSample(Guid.NewGuid(), Start, "nmea-1")));
        }
        finally { Cleanup(path); }
    }

    private static MooringSensorTraceSample CreateSample(Guid sessionId, DateTimeOffset timestamp, string source) =>
        new(sessionId, timestamp, source,
            Reading(25.1, timestamp, source), Reading(55.2, timestamp, source),
            Reading(90, timestamp, source), Reading(0.2, timestamp, source),
            Reading(180, timestamp, source), Reading(0, timestamp, source));

    private static MooringSensorReading Reading(
        double value, DateTimeOffset timestamp, string source, DataQuality quality = DataQuality.Valid) =>
        new(value, timestamp, source, quality);

    private static async Task<Guid> CreateSessionAsync(string path)
    {
        var store = new MooringSessionStore(path);
        await store.InitializeAsync();
        var sessionId = Guid.NewGuid();
        await store.AppendEventAsync(new MooringPhaseEvent(sessionId,
            MooringPhase.Preparation, MooringPhase.Preparation, Start, "Test session"));
        return sessionId;
    }

    private static string DatabasePath() =>
        Path.Combine(Path.GetTempPath(), $"captmate-mooring-trace-{Guid.NewGuid():N}", "sessions.db");

    private static void Cleanup(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
