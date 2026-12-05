using CaptMate.Core.S57;

namespace CaptMate.Enc.Tests.S57;

public sealed class S52DisplayPreferencesStoreTests
{
    [Fact]
    public async Task LoadsDefaultsWhenNoPreferencesFileExists()
    {
        var path = TestPath();
        try
        {
            var store = new S52DisplayPreferencesStore(path);
            var preferences = await store.LoadAsync();

            Assert.Equal(S52ColorScheme.Day, preferences.ColorScheme);
            Assert.Equal(5, preferences.SafetyDepthMeters);
            Assert.Equal(2, preferences.ShallowDepthMeters);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task SavesAndRestoresDisplayPreferences()
    {
        var path = TestPath();
        try
        {
            var store = new S52DisplayPreferencesStore(path);
            var expected = new S52DisplayPreferences(S52ColorScheme.Night, 8.5, 3.25);
            await store.SaveAsync(expected);

            var actual = await store.LoadAsync();

            Assert.Equal(expected.ColorScheme, actual.ColorScheme);
            Assert.Equal(expected.SafetyDepthMeters, actual.SafetyDepthMeters);
            Assert.Equal(expected.ShallowDepthMeters, actual.ShallowDepthMeters);
            Assert.Equal(new S52DisplaySettings(8.5, 3.25), actual.ToDisplaySettings());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task RejectsInvalidPersistedPaletteOrDepthValues()
    {
        var path = TestPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path,
                "{\"colorScheme\":99,\"safetyDepthMeters\":5,\"shallowDepthMeters\":2}");

            var store = new S52DisplayPreferencesStore(path);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.LoadAsync());
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void RejectsInvalidDepthPreferencesAtConstruction()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new S52DisplayPreferences(S52ColorScheme.Day, 2, 3));
    }

    private static string TestPath() =>
        Path.Combine(Path.GetTempPath(), $"captmate-s52-preferences-{Guid.NewGuid():N}", "display.json");

    private static void Cleanup(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
