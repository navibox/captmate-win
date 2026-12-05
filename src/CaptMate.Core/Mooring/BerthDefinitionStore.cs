using Microsoft.Data.Sqlite;

namespace CaptMate.Core.Mooring;

/// <summary>A named, persistable straight berth face in WGS-84 coordinates.</summary>
public sealed record BerthDefinition(
    string Id,
    string Name,
    GeoPosition Start,
    GeoPosition End)
{
    public BerthFace ToBerthFace() => new(Name, Start, End);
}

/// <summary>
/// SQLite-backed local berth catalogue. The database stores berth geometry only;
/// it does not store credentials or claim that a berth has been surveyed.
/// </summary>
public sealed class BerthDefinitionStore
{
    private readonly string _connectionString;

    public BerthDefinitionStore(string databasePath)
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
            Pooling = false
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Berths (
                Id TEXT NOT NULL PRIMARY KEY,
                Name TEXT NOT NULL,
                StartLatitude REAL NOT NULL,
                StartLongitude REAL NOT NULL,
                EndLatitude REAL NOT NULL,
                EndLongitude REAL NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Berths_Name ON Berths(Name);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(BerthDefinition berth, CancellationToken cancellationToken = default)
    {
        Validate(berth);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Berths (Id, Name, StartLatitude, StartLongitude, EndLatitude, EndLongitude)
            VALUES ($id, $name, $startLat, $startLon, $endLat, $endLon)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                StartLatitude = excluded.StartLatitude,
                StartLongitude = excluded.StartLongitude,
                EndLatitude = excluded.EndLatitude,
                EndLongitude = excluded.EndLongitude;
            """;
        command.Parameters.AddWithValue("$id", berth.Id);
        command.Parameters.AddWithValue("$name", berth.Name.Trim());
        command.Parameters.AddWithValue("$startLat", berth.Start.Latitude);
        command.Parameters.AddWithValue("$startLon", berth.Start.Longitude);
        command.Parameters.AddWithValue("$endLat", berth.End.Latitude);
        command.Parameters.AddWithValue("$endLon", berth.End.Longitude);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BerthDefinition>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, StartLatitude, StartLongitude, EndLatitude, EndLongitude
            FROM Berths ORDER BY Name COLLATE NOCASE, Id;
            """;

        var berths = new List<BerthDefinition>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            berths.Add(new BerthDefinition(
                reader.GetString(0),
                reader.GetString(1),
                new GeoPosition(reader.GetDouble(2), reader.GetDouble(3)),
                new GeoPosition(reader.GetDouble(4), reader.GetDouble(5))));
        }
        return berths.AsReadOnly();
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A berth ID is required.", nameof(id));

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Berths WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static void Validate(BerthDefinition berth)
    {
        ArgumentNullException.ThrowIfNull(berth);
        if (string.IsNullOrWhiteSpace(berth.Id))
            throw new ArgumentException("A berth ID is required.", nameof(berth));
        if (string.IsNullOrWhiteSpace(berth.Name))
            throw new ArgumentException("A berth name is required.", nameof(berth));

        ValidatePosition(berth.Start, nameof(berth.Start));
        ValidatePosition(berth.End, nameof(berth.End));

        const double earthRadius = 6371008.8;
        var meanLatitude = (berth.Start.Latitude + berth.End.Latitude) * Math.PI / 360;
        var east = (berth.End.Longitude - berth.Start.Longitude) * Math.PI / 180
                   * earthRadius * Math.Cos(meanLatitude);
        var north = (berth.End.Latitude - berth.Start.Latitude) * Math.PI / 180 * earthRadius;
        if (Math.Sqrt(east * east + north * north) < 1)
            throw new ArgumentException("Berth face endpoints must be at least one metre apart.", nameof(berth));
    }

    private static void ValidatePosition(GeoPosition position, string parameterName)
    {
        if (!double.IsFinite(position.Latitude) || position.Latitude is < -90 or > 90 ||
            !double.IsFinite(position.Longitude) || position.Longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(parameterName, "Berth coordinates must be valid WGS-84 values.");
    }
}
