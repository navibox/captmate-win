using Microsoft.Data.Sqlite;

namespace CaptMate.Core.Mooring;

/// <summary>A named, persistable berth polyline in WGS-84 coordinates.</summary>
public sealed record BerthDefinition(
    string Id,
    string Name,
    GeoPosition Start,
    GeoPosition End)
{
    /// <summary>Ordered vertices; omitted values preserve the legacy Start/End segment.</summary>
    public IReadOnlyList<GeoPosition> Points { get; init; } = new[] { Start, End };
    public IReadOnlyList<BerthFixture> Fixtures { get; init; } = Array.Empty<BerthFixture>();

    public BerthFace ToBerthFace() =>
        new BerthFace(Name, Start, End) { Points = Points?.ToArray() ?? new[] { Start, End } };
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
            CREATE TABLE IF NOT EXISTS Berths (
                Id TEXT NOT NULL PRIMARY KEY,
                Name TEXT NOT NULL,
                StartLatitude REAL NOT NULL,
                StartLongitude REAL NOT NULL,
                EndLatitude REAL NOT NULL,
                EndLongitude REAL NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Berths_Name ON Berths(Name);
            CREATE TABLE IF NOT EXISTS BerthVertices (
                BerthId TEXT NOT NULL,
                Sequence INTEGER NOT NULL,
                Latitude REAL NOT NULL,
                Longitude REAL NOT NULL,
                PRIMARY KEY (BerthId, Sequence),
                FOREIGN KEY (BerthId) REFERENCES Berths(Id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS BerthFixtures (
                BerthId TEXT NOT NULL,
                FixtureId TEXT NOT NULL,
                Name TEXT NOT NULL,
                Type INTEGER NOT NULL,
                Latitude REAL NOT NULL,
                Longitude REAL NOT NULL,
                SafeWorkingLoadTonnes REAL NULL,
                EnergyAbsorptionKiloJoules REAL NULL,
                ReactionForceKiloNewtons REAL NULL,
                PRIMARY KEY (BerthId, FixtureId),
                FOREIGN KEY (BerthId) REFERENCES Berths(Id) ON DELETE CASCADE
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(BerthDefinition berth, CancellationToken cancellationToken = default)
    {
        Validate(berth);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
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

        await using var verticesCommand = connection.CreateCommand();
        verticesCommand.Transaction = transaction;
        verticesCommand.CommandText = "DELETE FROM BerthVertices WHERE BerthId = $id;";
        verticesCommand.Parameters.AddWithValue("$id", berth.Id);
        await verticesCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var points = berth.Points?.ToArray() ?? new[] { berth.Start, berth.End };
        for (var i = 0; i < points.Length; i++)
        {
            await using var insertVertex = connection.CreateCommand();
            insertVertex.Transaction = transaction;
            insertVertex.CommandText = """
                INSERT INTO BerthVertices (BerthId, Sequence, Latitude, Longitude)
                VALUES ($id, $sequence, $latitude, $longitude);
                """;
            insertVertex.Parameters.AddWithValue("$id", berth.Id);
            insertVertex.Parameters.AddWithValue("$sequence", i);
            insertVertex.Parameters.AddWithValue("$latitude", points[i].Latitude);
            insertVertex.Parameters.AddWithValue("$longitude", points[i].Longitude);
            await insertVertex.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await using var deleteFixtures = connection.CreateCommand();
        deleteFixtures.Transaction = transaction;
        deleteFixtures.CommandText = "DELETE FROM BerthFixtures WHERE BerthId = $id;";
        deleteFixtures.Parameters.AddWithValue("$id", berth.Id);
        await deleteFixtures.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        foreach (var fixture in berth.Fixtures ?? Array.Empty<BerthFixture>())
        {
            await using var insertFixture = connection.CreateCommand();
            insertFixture.Transaction = transaction;
            insertFixture.CommandText = """
                INSERT INTO BerthFixtures (
                    BerthId, FixtureId, Name, Type, Latitude, Longitude,
                    SafeWorkingLoadTonnes, EnergyAbsorptionKiloJoules, ReactionForceKiloNewtons)
                VALUES (
                    $berthId, $fixtureId, $name, $type, $latitude, $longitude,
                    $safeWorkingLoad, $energyAbsorption, $reactionForce);
                """;
            insertFixture.Parameters.AddWithValue("$berthId", berth.Id);
            insertFixture.Parameters.AddWithValue("$fixtureId", fixture.Id);
            insertFixture.Parameters.AddWithValue("$name", fixture.Name.Trim());
            insertFixture.Parameters.AddWithValue("$type", (int)fixture.Type);
            insertFixture.Parameters.AddWithValue("$latitude", fixture.Position.Latitude);
            insertFixture.Parameters.AddWithValue("$longitude", fixture.Position.Longitude);
            insertFixture.Parameters.AddWithValue("$safeWorkingLoad", (object?)fixture.SafeWorkingLoadTonnes ?? DBNull.Value);
            insertFixture.Parameters.AddWithValue("$energyAbsorption", (object?)fixture.EnergyAbsorptionKiloJoules ?? DBNull.Value);
            insertFixture.Parameters.AddWithValue("$reactionForce", (object?)fixture.ReactionForceKiloNewtons ?? DBNull.Value);
            await insertFixture.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        transaction.Commit();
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

        var rows = new List<(string Id, string Name, GeoPosition Start, GeoPosition End)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((reader.GetString(0), reader.GetString(1),
                    new GeoPosition(reader.GetDouble(2), reader.GetDouble(3)),
                    new GeoPosition(reader.GetDouble(4), reader.GetDouble(5))));
            }
        }

        var berths = new List<BerthDefinition>(rows.Count);
        foreach (var row in rows)
        {
            var points = new List<GeoPosition>();
            await using var verticesCommand = connection.CreateCommand();
            verticesCommand.CommandText = """
                SELECT Latitude, Longitude FROM BerthVertices
                WHERE BerthId = $id ORDER BY Sequence;
                """;
            verticesCommand.Parameters.AddWithValue("$id", row.Id);
            await using (var verticesReader = await verticesCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await verticesReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    points.Add(new GeoPosition(verticesReader.GetDouble(0), verticesReader.GetDouble(1)));
            }
            // Existing databases have no BerthVertices rows; preserve their original segment.
            if (points.Count < 2) points = new List<GeoPosition> { row.Start, row.End };

            var fixtures = new List<BerthFixture>();
            await using var fixturesCommand = connection.CreateCommand();
            fixturesCommand.CommandText = """
                SELECT FixtureId, Name, Type, Latitude, Longitude,
                    SafeWorkingLoadTonnes, EnergyAbsorptionKiloJoules, ReactionForceKiloNewtons
                FROM BerthFixtures WHERE BerthId = $id ORDER BY FixtureId;
                """;
            fixturesCommand.Parameters.AddWithValue("$id", row.Id);
            await using (var fixturesReader = await fixturesCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await fixturesReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var typeValue = fixturesReader.GetInt32(2);
                    if (!Enum.IsDefined(typeof(BerthFixtureType), typeValue))
                        throw new InvalidDataException($"Berth fixture '{fixturesReader.GetString(0)}' has an unknown type.");
                    fixtures.Add(new BerthFixture(
                        fixturesReader.GetString(0), fixturesReader.GetString(1),
                        (BerthFixtureType)typeValue,
                        new GeoPosition(fixturesReader.GetDouble(3), fixturesReader.GetDouble(4)),
                        fixturesReader.IsDBNull(5) ? null : fixturesReader.GetDouble(5),
                        fixturesReader.IsDBNull(6) ? null : fixturesReader.GetDouble(6),
                        fixturesReader.IsDBNull(7) ? null : fixturesReader.GetDouble(7)));
                }
            }
            berths.Add(new BerthDefinition(row.Id, row.Name, row.Start, row.End)
            {
                Points = points.AsReadOnly(),
                Fixtures = fixtures.AsReadOnly()
            });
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
        var points = berth.Points?.ToArray() ?? new[] { berth.Start, berth.End };
        if (points.Length < 2)
            throw new ArgumentException("Berth polyline requires at least two points.", nameof(berth));
        if (points[0] != berth.Start || points[^1] != berth.End)
            throw new ArgumentException("Berth Start and End must match the first and last polyline vertices.", nameof(berth));

        var fixtures = berth.Fixtures ?? Array.Empty<BerthFixture>();
        var fixtureIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fixture in fixtures)
        {
            if (fixture is null)
                throw new ArgumentException("Berth fixture collection cannot contain null entries.", nameof(berth));
            if (string.IsNullOrWhiteSpace(fixture.Id) || !fixtureIds.Add(fixture.Id))
                throw new ArgumentException("Berth fixture IDs must be non-empty and unique within a berth.", nameof(berth));
            if (string.IsNullOrWhiteSpace(fixture.Name))
                throw new ArgumentException("Berth fixture names are required.", nameof(berth));
            if (!Enum.IsDefined(fixture.Type))
                throw new ArgumentOutOfRangeException(nameof(berth), "Berth fixture type is invalid.");
            ValidatePosition(fixture.Position, nameof(berth.Fixtures));

            ValidateOptionalPositive(fixture.SafeWorkingLoadTonnes, "bollard safe working load");
            ValidateOptionalPositive(fixture.EnergyAbsorptionKiloJoules, "fender energy absorption");
            ValidateOptionalPositive(fixture.ReactionForceKiloNewtons, "fender reaction force");
            if (fixture.Type == BerthFixtureType.Bollard &&
                (fixture.EnergyAbsorptionKiloJoules is not null || fixture.ReactionForceKiloNewtons is not null))
                throw new ArgumentException("Bollards cannot contain fender energy or reaction ratings.", nameof(berth));
            if (fixture.Type == BerthFixtureType.Fender && fixture.SafeWorkingLoadTonnes is not null)
                throw new ArgumentException("Fenders cannot contain bollard safe working load ratings.", nameof(berth));
        }

        const double earthRadius = 6371008.8;
        for (var i = 0; i < points.Length; i++)
        {
            ValidatePosition(points[i], nameof(berth.Points));
            if (i == 0) continue;
            var meanLatitude = (points[i - 1].Latitude + points[i].Latitude) * Math.PI / 360;
            var longitudeDelta = (points[i].Longitude - points[i - 1].Longitude + 540) % 360 - 180;
            var east = longitudeDelta * Math.PI / 180 * earthRadius * Math.Cos(meanLatitude);
            var north = (points[i].Latitude - points[i - 1].Latitude) * Math.PI / 180 * earthRadius;
            if (Math.Sqrt(east * east + north * north) < 0.01)
                throw new ArgumentException("Berth polyline contains a zero-length or near-duplicate segment.", nameof(berth));
        }
    }

    private static void ValidateOptionalPositive(double? value, string description)
    {
        if (value is double number && (!double.IsFinite(number) || number <= 0))
            throw new ArgumentOutOfRangeException(nameof(value),
                $"{description} must be finite and positive when supplied.");
    }

    private static void ValidatePosition(GeoPosition position, string parameterName)
    {
        if (!double.IsFinite(position.Latitude) || position.Latitude is < -90 or > 90 ||
            !double.IsFinite(position.Longitude) || position.Longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(parameterName, "Berth coordinates must be valid WGS-84 values.");
    }
}
