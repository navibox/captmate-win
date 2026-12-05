using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CaptMate.Core.Mooring;

public sealed record MooringSessionSummary(
    Guid SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUpdatedAt,
    MooringPhase CurrentPhase)
{
    public string DisplayName =>
        $"{StartedAt.ToLocalTime():yyyy-MM-dd HH:mm} · {CurrentPhase} · {SessionId.ToString("N")[..8]}";
}

/// <summary>
/// Durable, append-only local history for operator-controlled mooring sessions.
/// It records workflow events, not sensor traces or proof that a vessel is secured.
/// </summary>
public sealed class MooringSessionStore
{
    private readonly string _connectionString;

    public MooringSessionStore(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("A database path is required.", nameof(databasePath));

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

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
            CREATE TABLE IF NOT EXISTS MooringSessions (
                SessionId TEXT NOT NULL PRIMARY KEY,
                StartedAt TEXT NOT NULL,
                LastUpdatedAt TEXT NOT NULL,
                CurrentPhase TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS MooringPhaseEvents (
                SessionId TEXT NOT NULL,
                Sequence INTEGER NOT NULL,
                FromPhase TEXT NOT NULL,
                ToPhase TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                Note TEXT NULL,
                PRIMARY KEY (SessionId, Sequence),
                FOREIGN KEY (SessionId) REFERENCES MooringSessions(SessionId) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_MooringSessions_LastUpdated
                ON MooringSessions(LastUpdatedAt DESC);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AppendEventAsync(
        MooringPhaseEvent phaseEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(phaseEvent);
        if (phaseEvent.SessionId == Guid.Empty)
            throw new ArgumentException("A valid mooring session ID is required.", nameof(phaseEvent));
        if (!Enum.IsDefined(phaseEvent.From) || !Enum.IsDefined(phaseEvent.To))
            throw new ArgumentOutOfRangeException(nameof(phaseEvent), "Mooring phase is invalid.");
        if (phaseEvent.Timestamp == default)
            throw new ArgumentException("A phase event timestamp is required.", nameof(phaseEvent));
        if (phaseEvent.Note?.Length > 1024)
            throw new ArgumentException("Mooring phase notes cannot exceed 1024 characters.", nameof(phaseEvent));

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        string? currentPhase = null;
        string? lastTimestamp = null;
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = """
                SELECT CurrentPhase, LastUpdatedAt
                FROM MooringSessions WHERE SessionId = $id;
                """;
            read.Parameters.AddWithValue("$id", phaseEvent.SessionId.ToString("D"));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                currentPhase = reader.GetString(0);
                lastTimestamp = reader.GetString(1);
            }
        }

        var timestampText = phaseEvent.Timestamp.ToString("O", CultureInfo.InvariantCulture);
        var sequence = 1L;
        if (currentPhase is null)
        {
            if (phaseEvent.From != MooringPhase.Preparation ||
                phaseEvent.To != MooringPhase.Preparation)
                throw new InvalidOperationException("A mooring session must begin with its preparation event.");

            await using var create = connection.CreateCommand();
            create.Transaction = (SqliteTransaction)transaction;
            create.CommandText = """
                INSERT INTO MooringSessions (SessionId, StartedAt, LastUpdatedAt, CurrentPhase)
                VALUES ($id, $timestamp, $timestamp, $phase);
                """;
            create.Parameters.AddWithValue("$id", phaseEvent.SessionId.ToString("D"));
            create.Parameters.AddWithValue("$timestamp", timestampText);
            create.Parameters.AddWithValue("$phase", phaseEvent.To.ToString());
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (!Enum.TryParse<MooringPhase>(currentPhase, out var current))
                throw new InvalidDataException("Stored mooring session has an unknown phase.");
            if (current != phaseEvent.From)
                throw new InvalidOperationException("Mooring event does not continue the stored session phase.");
            if (!MooringStateMachine.IsAllowed(current, phaseEvent.To))
                throw new InvalidOperationException($"Transition from {current} to {phaseEvent.To} is not permitted.");
            var previousTimestamp = DateTimeOffset.Parse(
                lastTimestamp!, CultureInfo.InvariantCulture, DateTimeStyles.None);
            if (phaseEvent.Timestamp < previousTimestamp)
                throw new ArgumentOutOfRangeException(nameof(phaseEvent), "Mooring event timestamps must be monotonic.");

            await using var count = connection.CreateCommand();
            count.Transaction = (SqliteTransaction)transaction;
            count.CommandText = """
                SELECT COALESCE(MAX(Sequence), 0) + 1
                FROM MooringPhaseEvents WHERE SessionId = $id;
                """;
            count.Parameters.AddWithValue("$id", phaseEvent.SessionId.ToString("D"));
            sequence = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Could not determine the next mooring event sequence."));
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT INTO MooringPhaseEvents
                    (SessionId, Sequence, FromPhase, ToPhase, Timestamp, Note)
                VALUES ($id, $sequence, $from, $to, $timestamp, $note);
                """;
            insert.Parameters.AddWithValue("$id", phaseEvent.SessionId.ToString("D"));
            insert.Parameters.AddWithValue("$sequence", sequence);
            insert.Parameters.AddWithValue("$from", phaseEvent.From.ToString());
            insert.Parameters.AddWithValue("$to", phaseEvent.To.ToString());
            insert.Parameters.AddWithValue("$timestamp", timestampText);
            insert.Parameters.AddWithValue("$note", (object?)phaseEvent.Note ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var update = connection.CreateCommand())
        {
            update.Transaction = (SqliteTransaction)transaction;
            update.CommandText = """
                UPDATE MooringSessions
                SET LastUpdatedAt = $timestamp, CurrentPhase = $phase
                WHERE SessionId = $id;
                """;
            update.Parameters.AddWithValue("$timestamp", timestampText);
            update.Parameters.AddWithValue("$phase", phaseEvent.To.ToString());
            update.Parameters.AddWithValue("$id", phaseEvent.SessionId.ToString("D"));
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MooringPhaseEvent>> GetHistoryAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        if (sessionId == Guid.Empty)
            throw new ArgumentException("A valid mooring session ID is required.", nameof(sessionId));

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT FromPhase, ToPhase, Timestamp, Note
            FROM MooringPhaseEvents
            WHERE SessionId = $id
            ORDER BY Sequence;
            """;
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));

        var history = new List<MooringPhaseEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Enum.TryParse<MooringPhase>(reader.GetString(0), out var from) ||
                !Enum.TryParse<MooringPhase>(reader.GetString(1), out var to))
                throw new InvalidDataException("Stored mooring event contains an unknown phase.");
            history.Add(new MooringPhaseEvent(
                sessionId, from, to,
                DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.IsDBNull(3) ? null : reader.GetString(3)));
        }
        return history.AsReadOnly();
    }

    public async Task<IReadOnlyList<MooringSessionSummary>> GetSessionsAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(limit), "Session query limit must be between 1 and 1000.");

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, StartedAt, LastUpdatedAt, CurrentPhase
            FROM MooringSessions
            ORDER BY LastUpdatedAt DESC, SessionId
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var sessions = new List<MooringSessionSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var sessionId) ||
                !Enum.TryParse<MooringPhase>(reader.GetString(3), out var phase))
                throw new InvalidDataException("Stored mooring session metadata is invalid.");
            sessions.Add(new MooringSessionSummary(
                sessionId,
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                phase));
        }
        return sessions.AsReadOnly();
    }

    public async Task<MooringSessionSummary?> GetLatestSessionAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, StartedAt, LastUpdatedAt, CurrentPhase
            FROM MooringSessions
            ORDER BY LastUpdatedAt DESC, SessionId
            LIMIT 1;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;
        if (!Guid.TryParse(reader.GetString(0), out var sessionId) ||
            !Enum.TryParse<MooringPhase>(reader.GetString(3), out var phase))
            throw new InvalidDataException("Stored mooring session metadata is invalid.");
        return new MooringSessionSummary(
            sessionId,
            DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            phase);
    }
}
