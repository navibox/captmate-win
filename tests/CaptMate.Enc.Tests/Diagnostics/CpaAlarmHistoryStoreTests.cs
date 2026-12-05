using CaptMate.Core.Diagnostics;
using CaptMate.Core.Models;

namespace CaptMate.Core.Tests.Diagnostics;

public sealed class CpaAlarmHistoryStoreTests
{
    [Fact]
    public async Task AppendsAndRestoresAlarmTransitions()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-cpa-history-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "alarms.jsonl");
        try
        {
            var store = new CpaAlarmHistoryStore(path);
            Assert.Empty(await store.ReadAllAsync());
            var raised = new CpaAlarmSnapshot(123456789, CpaAlarmState.Warning,
                0.4, 8, DateTimeOffset.Parse("2026-12-05T10:00:00Z"),
                DateTimeOffset.Parse("2026-12-05T10:00:00Z"), null, "CPA inside threshold.");
            var acknowledged = raised with
            {
                State = CpaAlarmState.Acknowledged,
                UpdatedAt = raised.UpdatedAt.AddSeconds(5),
                AcknowledgedAt = raised.UpdatedAt.AddSeconds(5)
            };
            var cleared = acknowledged with
            {
                State = CpaAlarmState.Cleared,
                UpdatedAt = raised.UpdatedAt.AddMinutes(1),
                Detail = "Risk condition cleared."
            };

            await store.AppendAsync(raised);
            await store.AppendAsync(acknowledged);
            await store.AppendAsync(cleared);

            var history = await store.ReadAllAsync();
            Assert.Equal(new[] { raised, acknowledged, cleared }, history);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(0u, CpaAlarmState.Warning, 0.4d, 8d)]
    [InlineData(123456789u, (CpaAlarmState)99, 0.4d, 8d)]
    [InlineData(123456789u, CpaAlarmState.Warning, double.NaN, 8d)]
    [InlineData(123456789u, CpaAlarmState.Warning, 0.4d, double.PositiveInfinity)]
    public async Task RejectsInvalidAlarmSnapshots(
        uint mmsi, CpaAlarmState state, double? cpa, double? tcpa)
    {
        var store = new CpaAlarmHistoryStore(Path.Combine(Path.GetTempPath(),
            $"captmate-cpa-history-{Guid.NewGuid():N}", "alarms.jsonl"));
        var now = DateTimeOffset.Parse("2026-12-05T10:00:00Z");
        var snapshot = new CpaAlarmSnapshot(mmsi, state, cpa, tcpa, now, now, null, null);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendAsync(snapshot));
    }

    [Fact]
    public async Task ReportsCorruptHistoryInsteadOfSilentlyDroppingEntries()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"captmate-cpa-history-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "alarms.jsonl");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{not-json}");
            var store = new CpaAlarmHistoryStore(path);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAllAsync());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
