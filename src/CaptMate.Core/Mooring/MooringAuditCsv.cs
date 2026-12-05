using System.Globalization;
using System.Text;

namespace CaptMate.Core.Mooring;

/// <summary>Creates a portable CSV export of persisted operator-controlled mooring phase events.</summary>
public static class MooringAuditCsv
{
    public static string Export(Guid sessionId, IReadOnlyList<MooringPhaseEvent> history)
    {
        if (sessionId == Guid.Empty)
            throw new ArgumentException("A valid mooring session ID is required.", nameof(sessionId));
        ArgumentNullException.ThrowIfNull(history);

        var builder = new StringBuilder();
        builder.AppendLine("SessionId,Sequence,Timestamp,FromPhase,ToPhase,Note");
        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            if (entry.SessionId != sessionId)
                throw new ArgumentException("Mooring history contains an event from another session.", nameof(history));
            if (!Enum.IsDefined(entry.From) || !Enum.IsDefined(entry.To) || entry.Timestamp == default)
                throw new ArgumentException("Mooring history contains an invalid event.", nameof(history));

            AppendRow(builder,
                sessionId.ToString("D"),
                (index + 1).ToString(CultureInfo.InvariantCulture),
                entry.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                entry.From.ToString(),
                entry.To.ToString(),
                entry.Note ?? string.Empty);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Exports phase events, raw source-tagged sensor readings and integrity counts
    /// as one long-form CSV report for a single mooring session.
    /// </summary>
    public static string ExportFullReport(
        Guid sessionId,
        IReadOnlyList<MooringPhaseEvent> history,
        IReadOnlyList<MooringSensorTraceSample> samples,
        MooringSensorTraceSummary summary)
    {
        if (sessionId == Guid.Empty)
            throw new ArgumentException("A valid mooring session ID is required.", nameof(sessionId));
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(summary);
        if (summary.SessionId != sessionId)
            throw new ArgumentException("Sensor integrity summary belongs to another session.", nameof(summary));
        if (summary.SampleCount != samples.Count)
            throw new ArgumentException("Sensor summary and exported sample counts do not match.", nameof(summary));

        var builder = new StringBuilder();
        builder.AppendLine("RecordType,SessionId,Sequence,Timestamp,FromPhase,ToPhase,Note,SelectedSourceId,Sensor,Value,ReceivedAt,SourceId,Quality,IntegrityMetric,IntegrityValue");

        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            if (entry.SessionId != sessionId || !Enum.IsDefined(entry.From) ||
                !Enum.IsDefined(entry.To) || entry.Timestamp == default)
                throw new ArgumentException("Mooring history contains an invalid or foreign event.", nameof(history));

            AppendRow(builder, "PHASE_EVENT", sessionId.ToString("D"),
                (index + 1).ToString(CultureInfo.InvariantCulture),
                entry.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                entry.From.ToString(), entry.To.ToString(), entry.Note ?? string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                string.Empty, string.Empty, string.Empty);
        }

        DateTimeOffset? previousSampleAt = null;
        var sequence = 0;
        foreach (var sample in samples)
        {
            if (sample is null || sample.SessionId != sessionId ||
                sample.RecordedAt == default || string.IsNullOrWhiteSpace(sample.SelectedSourceId))
                throw new ArgumentException("Sensor trace contains an invalid or foreign sample.", nameof(samples));
            if (previousSampleAt is not null && sample.RecordedAt < previousSampleAt)
                throw new ArgumentException("Sensor trace samples are not in timestamp order.", nameof(samples));
            previousSampleAt = sample.RecordedAt;
            sequence++;

            AppendSensor("Latitude", sample.Latitude);
            AppendSensor("Longitude", sample.Longitude);
            AppendSensor("HeadingTrue", sample.HeadingTrue);
            AppendSensor("SpeedOverGroundKnots", sample.SpeedOverGround);
            AppendSensor("CourseOverGroundTrue", sample.CourseOverGround);
            AppendSensor("RateOfTurnDegreesPerMinute", sample.RateOfTurn);

            void AppendSensor(string sensor, MooringSensorReading reading)
            {
                if (reading is null)
                    throw new ArgumentException($"Sensor trace {sensor} reading is missing.", nameof(samples));
                if (reading.Value is null)
                {
                    if (reading.ReceivedAt is not null || reading.SourceId is not null || reading.Quality is not null)
                        throw new ArgumentException($"Sensor trace {sensor} has provenance without a value.", nameof(samples));
                }
                else if (!double.IsFinite(reading.Value.Value) || reading.ReceivedAt is null ||
                    string.IsNullOrWhiteSpace(reading.SourceId) || reading.Quality is null ||
                    !Enum.IsDefined(reading.Quality.Value))
                    throw new ArgumentException($"Sensor trace {sensor} has invalid value provenance.", nameof(samples));

                AppendRow(builder, "SENSOR_READING", sessionId.ToString("D"),
                    sequence.ToString(CultureInfo.InvariantCulture),
                    sample.RecordedAt.ToString("O", CultureInfo.InvariantCulture),
                    string.Empty, string.Empty, string.Empty, sample.SelectedSourceId, sensor,
                    reading.Value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
                    reading.ReceivedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                    reading.SourceId ?? string.Empty, reading.Quality?.ToString() ?? string.Empty,
                    string.Empty, string.Empty);
            }
        }

        AppendIntegrity("SampleCount", summary.SampleCount);
        AppendIntegrity("CompleteRequiredSamples", summary.CompleteRequiredSamples);
        AppendIntegrity("IncompleteRequiredSamples", summary.IncompleteRequiredSamples);
        AppendIntegrity("EstimatedRequiredSamples", summary.EstimatedRequiredSamples);
        AppendIntegrity("InvalidRequiredSamples", summary.InvalidRequiredSamples);
        AppendIntegrity("StaleRequiredSamples", summary.StaleRequiredSamples);
        AppendIntegrity("MixedSourceSamples", summary.MixedSourceSamples);
        foreach (var item in summary.MissingBySensor.OrderBy(item => item.Key, StringComparer.Ordinal))
            AppendIntegrity($"Missing:{item.Key}", item.Value);

        return builder.ToString();

        void AppendIntegrity(string metric, int value) =>
            AppendRow(builder, "INTEGRITY", sessionId.ToString("D"), string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                metric, value.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendRow(StringBuilder builder, params string[] fields)
    {
        for (var index = 0; index < fields.Length; index++)
        {
            if (index > 0) builder.Append(',');
            builder.Append('"').Append(fields[index].Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }
        builder.AppendLine();
    }
}
