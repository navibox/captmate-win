namespace CaptMate.Core.S57;

/// <summary>Applies one sequential S-57 update cell to an already loaded base cell.</summary>
public sealed class EncUpdateApplier
{
    public ChartDataset Apply(ChartDataset baseChart, Stream updateCell)
    {
        ArgumentNullException.ThrowIfNull(baseChart);
        ArgumentNullException.ThrowIfNull(updateCell);

        var update = new EncChartReader().Read(updateCell, baseChart.DatasetName, baseChart.DisplayParameters);
        return Apply(baseChart, update);
    }

    public ChartDataset Apply(ChartDataset baseChart, ChartDataset update)
    {
        ArgumentNullException.ThrowIfNull(baseChart);
        ArgumentNullException.ThrowIfNull(update);
        foreach (var feature in update.Features.Values.OrderBy(f => f.Frid.RecordId))
            baseChart.ApplyFeatureUpdate(feature);
        foreach (var spatial in update.SpatialObjects.Values
                     .OrderBy(s => s.Identifier.RecordName).ThenBy(s => s.Identifier.RecordId))
            baseChart.ApplySpatialUpdate(spatial);
        if (update.Edition is not null) baseChart.Edition = update.Edition;
        if (update.UpdateNumber is not null) baseChart.UpdateNumber = update.UpdateNumber;
        return baseChart;
    }
}
