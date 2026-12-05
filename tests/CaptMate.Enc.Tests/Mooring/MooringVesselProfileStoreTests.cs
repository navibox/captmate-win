using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringVesselProfileStoreTests
{
    [Fact]
    public async Task SavesLoadsUpdatesAndDeletesVesselProfiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-vessels-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "vessels.json");
        try
        {
            var store = new MooringVesselProfileStore(path);
            Assert.Empty(await store.LoadAllAsync());

            var profile = new MooringVesselProfile(
                "vessel-1", "  Test Vessel  ", 120, 22, 5.5, 1.2);
            await store.SaveAsync(profile);

            var loaded = Assert.Single(await store.LoadAllAsync());
            Assert.Equal("Test Vessel", loaded.Name);
            Assert.Equal(120, loaded.ToGeometry().LengthMetres);
            Assert.Equal(22, loaded.ToGeometry().BeamMetres);

            await store.SaveAsync(loaded with { Name = "Updated Vessel", LengthMetres = 125 });
            var updated = Assert.Single(await store.LoadAllAsync());
            Assert.Equal("Updated Vessel", updated.Name);
            Assert.Equal(125, updated.LengthMetres);

            Assert.True(await store.DeleteAsync("vessel-1"));
            Assert.Empty(await store.LoadAllAsync());
            Assert.False(await store.DeleteAsync("vessel-1"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(double.NaN, 20, 0, 0)]
    [InlineData(100, double.PositiveInfinity, 0, 0)]
    [InlineData(100, 20, double.NegativeInfinity, 0)]
    [InlineData(100, 20, 0, 201)]
    [InlineData(0, 20, 0, 0)]
    public void RejectsInvalidVesselGeometry(
        double length, double beam, double forwardOffset, double starboardOffset)
    {
        var profile = new MooringVesselProfile(
            "bad", "Invalid", length, beam, forwardOffset, starboardOffset);

        Assert.NotEmpty(profile.Validate());
        Assert.Throws<ArgumentException>(() => profile.ToGeometry());
    }

    [Fact]
    public async Task RejectsCorruptOrDuplicateProfilesOnLoad()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-vessels-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "vessels.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path,
                """[{"id":"v1","name":"A","lengthMetres":100,"beamMetres":20,"antennaForwardOfCentreMetres":0,"antennaStarboardOfCentreMetres":0},{"id":"v1","name":"B","lengthMetres":100,"beamMetres":20,"antennaForwardOfCentreMetres":0,"antennaStarboardOfCentreMetres":0}]""");
            var store = new MooringVesselProfileStore(path);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAllAsync());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
