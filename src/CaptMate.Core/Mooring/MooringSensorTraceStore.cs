using System.Globalization;
using System.Text.Json;
using CaptMate.Core.Models;
using Microsoft.Data.Sqlite;

namespace CaptMate.Core.Mooring;

/// <summary>A single sensor value with its original receive time, source and quality.</summary>
public sealed record MooringSensorReading(
    double? Value,
    DateTimeOffset? ReceivedAt,
    string? SourceId,
    DataQuality? Quality)
{
    public static MooringSensorReading From(DataValue<double>? value) =>
        value is null
            ? new MooringSensorReading(null, null, null, null)
            : new MooringSensorReading(value.Value, value.ReceivedAt, value.SourceId, value.Quality);
}

/// <summary>
/// Immutable record of the exact navigation values considered during one mooring
/// advisory update. Values are copied from source-tagged NMEA state, never synthesized.
/// </summary>
public sealed record MooringSensorTraceSample(
    Guid SessionId,
    DateTimeOffset RecordedAt,
    string SelectedSourceId,
    MooringSensorReading Latitude,
    MooringSensorReading Longitude,
    MooringSensorReading HeadingTrue,
    MooringSensorReading SpeedOverGround,
    MooringSensorReading CourseOverGround,
    MooringSensorReading RateOfTurn)
{
    public static MooringSensorTraceSample FromVesselState(
        Guid sessionId,
        DateTimeOffset recordedAt,
        string selectedSourceId,
        VesselState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new MooringSensorTraceSample(
            sessionId, recordedAt, selectedSourceId,
            MooringSensorReading.From(state.LatitudeDegrees),
            MooringSensorReading.From(state.LongitudeDegrees),
            MooringSensorReading.From(state.HeadingTrueDegrees),
            MooringSensorReading.From(state.SpeedOverGroundKnots),
            MooringSensorReading.From(state.CourseOverGroundDegrees),
            MooringSensorReading.From(state.RateOfTurnDegreesPerMinute));
    }
}

public sealed record MooringSensorTraceSummary(
    Guid SessionId,
    int SampleCount,
    DateTimeOffset? FirstSampleAt,
    DateTimeOffset? LastSampleAt,
    int CompleteRequiredSamples,
    int IncompleteRequiredSamples,
    int EstimatedRequiredSamples,
    int InvalidRequiredSamples,
    int StaleRequiredSamples,
    int MixedSourceSamples,
    IReadOnlyDictionary<string, int> MissingBySensor);

/// <summary>
/// Append-only sensor provenance trace stored alongside the operator's mooring session.
/// The trace is diagnostic evidence of received inputs, not a certified sensor recorder.
/// </summary>
public sealed class MooringSensorTraceStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _connectionString;
    private readonly SemaphoreSlim _appendGate = new(1, 1);

    public MooringSensorTraceStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            ForeignKeys = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS MooringSensorSamples (
                SessionId TEXT NOT NULL,
                Sequence INTEGER NOT NULL,
                RecordedAt TEXT NOT NULL,
                SelectedSourceId TEXT NOT NULL,
                PayloadJson TEXT NOT NULL,
                PRIMARY KEY (SessionId, Sequence),
                FOREIGN KEY (SessionId) REFERENCES MooringSessions(SessionId) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_MooringSensorSamples_RecordedAt
                ON MooringSensorSamples(SessionId, RecordedAt);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AppendAsync(
        MooringSensorTraceSample sample,
        CancellationToken cancellationToken = default)
    {
        await _appendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
        Validate(sample);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        long sequence;
        await using (var query = connection.CreateCommand())
        {
            query.Transaction = (SqliteTransaction)transaction;
            query.CommandText = """
                SELECT COALESCE(MAX(Sequence), 0), MAX(RecordedAt)
                FROM MooringSensorSamples WHERE SessionId = $id;
                """;
            query.Parameters.AddWithValue("$id", sample.SessionId.ToString("D"));
            await using var reader = await query.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                throw new InvalidDataException("Could not read mooring sensor trace sequence.");
            sequence = reader.GetInt64(0) + 1;
            if (!reader.IsDBNull(1))
            {
                var previous = DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind);
                if (sample.RecordedAt < previous)
                    throw new ArgumentOutOfRangeException(nameof(sample), "Sensor trace timestamps must be monotonic.");
            }
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT INTO MooringSensorSamples
                    (SessionId, Sequence, RecordedAt, SelectedSourceId, PayloadJson)
                VALUES ($id, $sequence, $recordedAt, $source, $payload);
                """;
            insert.Parameters.AddWithValue("$id", sample.SessionId.ToString("D"));
            insert.Parameters.AddWithValue("$sequence", sequence);
            insert.Parameters.AddWithValue("$recordedAt", sample.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
            insert.Parameters.AddWithValue("$source", sample.SelectedSourceId);
            insert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(sample, JsonOptions));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _appendGate.Release();
        }
    }

    public async Task<IReadOnlyList<MooringSensorTraceSample>> GetSamplesAsync(
        Guid sessionId,
        int limit = 10000,
        CancellationToken cancellationToken = default)
    {
        if (sessionId == Guid.Empty) throw new ArgumentException("A valid session ID is required.", nameof(sessionId));
        if (limit is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(limit));

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT PayloadJson FROM MooringSensorSamples
            WHERE SessionId = $id ORDER BY Sequence DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        command.Parameters.AddWithValue("$limit", limit);
        var samples = new List<MooringSensorTraceSample>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var sample = JsonSerializer.Deserialize<MooringSensorTraceSample>(reader.GetString(0), JsonOptions)
                ?? throw new InvalidDataException("Stored mooring sensor trace sample is empty.");
            Validate(sample);
            samples.Add(sample);
        }
        samples.Reverse();
        return samples.AsReadOnly();
    }

    public async Task<MooringSensorTraceSummary> GetSummaryAsync(
        Guid sessionId,
        TimeSpan? maximumAge = null,
        CancellationToken cancellationToken = default)
    {
        maximumAge ??= TimeSpan.FromSeconds(3);
        if (maximumAge.Value <= TimeSpan.Zero || maximumAge.Value > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(maximumAge));
        var samples = await GetSamplesAsync(sessionId, 100000, cancellationToken).ConfigureAwait(false);
        var missing = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Position"] = 0, ["Heading"] = 0, ["SOG"] = 0, ["COG"] = 0
        };
        var complete = 0;
        var incomplete = 0;
        var estimated = 0;
        var invalid = 0;
        var stale = 0;
        var mixedSource = 0;

        foreach (var sample in samples)
        {
            var required = new[]
            {
                sample.Latitude, sample.Longitude, sample.HeadingTrue,
                sample.SpeedOverGround, sample.CourseOverGround
            };
            var missingRequired = false;
            if (!Present(sample.Latitude) || !Present(sample.Longitude))
            {
                missing["Position"]++;
                missingRequired = true;
            }
            if (!Present(sample.HeadingTrue)) { missing["Heading"]++; missingRequired = true; }
            if (!Present(sample.SpeedOverGround)) { missing["SOG"]++; missingRequired = true; }
            if (!Present(sample.CourseOverGround)) { missing["COG"]++; missingRequired = true; }

            if (required.Any(item => item.Quality is DataQuality.Invalid or DataQuality.Stale or DataQuality.Unavailable))
                invalid++;
            else if (required.Where(Present).Any(item =>
                sample.RecordedAt - item.ReceivedAt!.Value > maximumAge.Value ||
                item.ReceivedAt!.Value - sample.RecordedAt > TimeSpan.FromSeconds(2)))
                stale++;
            else if (required.Any(item => item.Quality == DataQuality.Estimated))
                estimated++;
            else if (!missingRequired && required.All(item => item.Quality == DataQuality.Valid))
                complete++;

            if (missingRequired) incomplete++;
            var sources = required.Where(item => item.SourceId is not null)
                .Select(item => item.SourceId!).Distinct(StringComparer.Ordinal).ToArray();
            if (sources.Length > 1) mixedSource++;
        }

        return new MooringSensorTraceSummary(sessionId, samples.Count,
            samples.Count == 0 ? null : samples[0].RecordedAt,
            samples.Count == 0 ? null : samples[^1].RecordedAt,
            complete, incomplete, estimated, invalid, stale, mixedSource, missing);
    }

    private static bool Present(MooringSensorReading reading) =>
        reading.Value is not null && reading.ReceivedAt is not null &&
        !string.IsNullOrWhiteSpace(reading.SourceId) && reading.Quality is not null;

    private static void Validate(MooringSensorTraceSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (sample.SessionId == Guid.Empty) throw new ArgumentException("A valid session ID is required.", nameof(sample));
        if (sample.RecordedAt == default) throw new ArgumentException("A trace timestamp is required.", nameof(sample));
        ArgumentException.ThrowIfNullOrWhiteSpace(sample.SelectedSourceId);
        ValidateReading(sample.Latitude, "Latitude");
        ValidateReading(sample.Longitude, "Longitude");
        ValidateReading(sample.HeadingTrue, "Heading");
        ValidateReading(sample.SpeedOverGround, "SOG");
        ValidateReading(sample.CourseOverGround, "COG");
        ValidateReading(sample.RateOfTurn, "ROT");
    }

    private static void ValidateReading(MooringSensorReading reading, string name)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.Value is null)
        {
            if (reading.ReceivedAt is not null || reading.SourceId is not null || reading.Quality is not null)
                throw new ArgumentException($"{name} trace metadata cannot exist without a value.");
            return;
        }
        if (!double.IsFinite(reading.Value.Value) || reading.ReceivedAt is null ||
            string.IsNullOrWhiteSpace(reading.SourceId) || reading.Quality is null ||
            !Enum.IsDefined(reading.Quality.Value))
            throw new ArgumentException($"{name} trace value or provenance is invalid.");
    }
}


/// <summary>CSV export of recorded sensor values with their original source provenance.</summary>
public static class MooringSensorTraceCsv
{
    public static string Export(IEnumerable<MooringSensorTraceSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var rows = samples.ToArray();
        foreach (var sample in rows)
            ArgumentNullException.ThrowIfNull(sample);

        var builder = new System.Text.StringBuilder();
        builder.AppendLine("SessionId,RecordedAt,SelectedSourceId,Sensor,Value,ReceivedAt,SourceId,Quality");
        foreach (var sample in rows)
        {
            Append(sample, "Latitude", sample.Latitude);
            Append(sample, "Longitude", sample.Longitude);
            Append(sample, "HeadingTrue", sample.HeadingTrue);
            Append(sample, "SpeedOverGroundKnots", sample.SpeedOverGround);
            Append(sample, "CourseOverGroundTrue", sample.CourseOverGround);
            Append(sample, "RateOfTurnDegreesPerMinute", sample.RateOfTurn);

            void Append(MooringSensorTraceSample owner, string sensor, MooringSensorReading reading)
            {
                builder.Append(Csv(owner.SessionId.ToString("D"))).Append(',')
                    .Append(Csv(owner.RecordedAt.ToString("O", CultureInfo.InvariantCulture))).Append(',')
                    .Append(Csv(owner.SelectedSourceId)).Append(',')
                    .Append(Csv(sensor)).Append(',')
                    .Append(reading.Value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
                    .Append(Csv(reading.ReceivedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty)).Append(',')
                    .Append(Csv(reading.SourceId ?? string.Empty)).Append(',')
                    .Append(Csv(reading.Quality?.ToString() ?? string.Empty)).AppendLine();
            }
        }
        return builder.ToString();
    }

    private static string Csv(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
}
