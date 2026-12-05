using CaptMate.Core.Mooring;

namespace CaptMate.Enc.Tests.Mooring;

public sealed class MooringLimitsStoreTests
{
    [Fact]
    public async Task LoadsDefaultsAndRoundTripsValidatedLimits()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-limits-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "mooring-limits.json");
        try
        {
            var store = new MooringLimitsStore(path);
            Assert.Equal(MooringLimits.Default, await store.LoadAsync());

            var limits = new MooringLimits(
                TimeSpan.FromSeconds(5), 40, 15, 4, 0.8, 0.3);
            await store.SaveAsync(limits);

            Assert.Equal(limits, await store.LoadAsync());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsCorruptOrInvalidPersistedLimits()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-limits-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "mooring-limits.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, """{"maximumFixAge":"00:00:03","cautionDistanceMetres":2,"warningDistanceMetres":5,"criticalDistanceMetres":3,"maximumClosingSpeedKnots":1,"maximumLateralSpeedKnots":0.5}""");

            var store = new MooringLimitsStore(path);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveRejectsNonFiniteAndInconsistentThresholds()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-limits-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "mooring-limits.json");
        try
        {
            var store = new MooringLimitsStore(path);
            var nonFinite = MooringLimits.Default with { CautionDistanceMetres = double.NaN };
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(nonFinite));

            var inconsistent = MooringLimits.Default with
            {
                WarningDistanceMetres = 35
            };
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(inconsistent));

            Assert.False(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
