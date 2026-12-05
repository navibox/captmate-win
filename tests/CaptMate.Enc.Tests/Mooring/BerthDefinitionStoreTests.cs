using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class BerthDefinitionStoreTests
{
    [Fact]
    public async Task SavesLoadsUpdatesAndDeletesBerthDefinitions()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"captmate-berths-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();

            var berth = new BerthDefinition("berth-1", "  North Pier  ",
                new GeoPosition(25.1, 55.2), new GeoPosition(25.101, 55.2));
            await store.SaveAsync(berth);

            var loaded = Assert.Single(await store.GetAllAsync());
            Assert.Equal("North Pier", loaded.Name);
            Assert.Equal(berth.Start, loaded.Start);
            Assert.Equal(berth.End, loaded.End);

            await store.SaveAsync(loaded with { Name = "Updated Pier" });
            Assert.Equal("Updated Pier", Assert.Single(await store.GetAllAsync()).Name);

            Assert.True(await store.DeleteAsync("berth-1"));
            Assert.Empty(await store.GetAllAsync());
            Assert.False(await store.DeleteAsync("berth-1"));
        }
        finally
        {
            var directory = Path.GetDirectoryName(databasePath)!;
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SavesAndRestoresOrderedPolylineVertices()
    {
        var databasePath = Path.Combine(Path.GetTempPath(),
            $"captmate-berth-polyline-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();
            var points = new[]
            {
                new GeoPosition(25.1, 55.2),
                new GeoPosition(25.101, 55.2),
                new GeoPosition(25.101, 55.202)
            };
            var berth = new BerthDefinition("polyline", "L Pier", points[0], points[^1])
            {
                Points = points
            };

            await store.SaveAsync(berth);
            var loaded = Assert.Single(await store.GetAllAsync());

            Assert.Equal(points, loaded.Points);
            Assert.Equal(points, loaded.ToBerthFace().Points);
        }
        finally
        {
            SqliteCleanup(databasePath);
        }
    }

    [Fact]
    public async Task SavesLoadsAndReplacesBerthFixtures()
    {
        var databasePath = Path.Combine(Path.GetTempPath(),
            $"captmate-berth-fixtures-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();
            var start = new GeoPosition(25.1, 55.2);
            var end = new GeoPosition(25.101, 55.2);
            var fixtures = new[]
            {
                new BerthFixture("fender-1", "Fender A", BerthFixtureType.Fender,
                    new GeoPosition(25.1002, 55.2), EnergyAbsorptionKiloJoules: 450,
                    ReactionForceKiloNewtons: 320),
                new BerthFixture("bollard-1", "Bollard 1", BerthFixtureType.Bollard,
                    new GeoPosition(25.1008, 55.2), SafeWorkingLoadTonnes: 80)
            };
            var berth = new BerthDefinition("berth-fixtures", "Test berth", start, end)
            {
                Fixtures = fixtures
            };

            await store.SaveAsync(berth);
            var loaded = Assert.Single(await store.GetAllAsync());
            Assert.Equal(fixtures.OrderBy(item => item.Id), loaded.Fixtures);

            await store.SaveAsync(loaded with { Fixtures = [fixtures[1]] });
            var updated = Assert.Single(await store.GetAllAsync());
            Assert.Equal(new[] { fixtures[1] }, updated.Fixtures);

            Assert.True(await store.DeleteAsync(berth.Id));
            Assert.Empty(await store.GetAllAsync());
        }
        finally
        {
            SqliteCleanup(databasePath);
        }
    }

    [Fact]
    public async Task RejectsFixtureRatingsThatDoNotMatchFixtureType()
    {
        var databasePath = Path.Combine(Path.GetTempPath(),
            $"captmate-berth-fixtures-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();
            var start = new GeoPosition(25.1, 55.2);
            var end = new GeoPosition(25.101, 55.2);
            var berth = new BerthDefinition("bad-fixture", "Test berth", start, end)
            {
                Fixtures =
                [
                    new BerthFixture("fender", "Fender", BerthFixtureType.Fender,
                        start, SafeWorkingLoadTonnes: 20)
                ]
            };

            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(berth));
        }
        finally
        {
            SqliteCleanup(databasePath);
        }
    }

    [Fact]
    public async Task RejectsDuplicateFixtureIdsAndNonPositiveRatings()
    {
        var databasePath = Path.Combine(Path.GetTempPath(),
            $"captmate-berth-fixtures-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();
            var start = new GeoPosition(25.1, 55.2);
            var end = new GeoPosition(25.101, 55.2);
            var duplicate = new BerthDefinition("duplicate-fixture", "Test berth", start, end)
            {
                Fixtures =
                [
                    new BerthFixture("same", "Fender A", BerthFixtureType.Fender, start),
                    new BerthFixture("same", "Fender B", BerthFixtureType.Fender, end)
                ]
            };
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(duplicate));

            var invalidRating = duplicate with
            {
                Id = "invalid-rating",
                Fixtures =
                [
                    new BerthFixture("bollard", "Bollard", BerthFixtureType.Bollard,
                        start, SafeWorkingLoadTonnes: 0)
                ]
            };
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SaveAsync(invalidRating));
        }
        finally
        {
            SqliteCleanup(databasePath);
        }
    }

    [Fact]
    public async Task RejectsInvalidCoordinatesAndDegenerateBerthFace()
    {
        var databasePath = Path.Combine(Path.GetTempPath(),
            $"captmate-berths-{Guid.NewGuid():N}", "berths.db");
        try
        {
            var store = new BerthDefinitionStore(databasePath);
            await store.InitializeAsync();

            var invalid = new BerthDefinition("bad", "Bad",
                new GeoPosition(91, 0), new GeoPosition(92, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SaveAsync(invalid));

            var degenerate = new BerthDefinition("short", "Short",
                new GeoPosition(25, 55), new GeoPosition(25, 55));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(degenerate));
        }
        finally
        {
            SqliteCleanup(databasePath);
        }
    }

    private static void SqliteCleanup(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
        var directory = Path.GetDirectoryName(path);
        if (directory is not null && Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
