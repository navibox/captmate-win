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
