namespace CaptMate.Core.S57;

/// <summary>
/// Applies one sequential S-57 update cell as a copy-on-write transaction.
/// Record versions and update instructions are checked before the returned chart is committed.
/// </summary>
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

        var candidate = baseChart.CloneForUpdate();
        foreach (var feature in update.Features.Values.OrderBy(item => item.Frid.RecordId))
            ApplyFeature(candidate, feature);
        foreach (var spatial in update.SpatialObjects.Values
                     .OrderBy(item => item.Identifier.RecordName)
                     .ThenBy(item => item.Identifier.RecordId))
            ApplySpatial(candidate, spatial);

        if (update.Edition is not null) candidate.Edition = update.Edition;
        if (update.UpdateNumber is not null) candidate.UpdateNumber = update.UpdateNumber;
        return candidate;
    }

    private static void ApplyFeature(ChartDataset chart, FeatureObject update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var identifier = update.Frid;
        if (identifier.RecordName != 100 || identifier.RecordId == 0 ||
            identifier.RecordVersion is < 1 or > 999)
            throw new InvalidDataException("S-57 FRID identity or record version is invalid.");

        var exists = chart.Features.TryGetValue(identifier.RecordId, out var target);
        switch (identifier.UpdateInstruction)
        {
            case 1:
                if (exists || identifier.RecordVersion != 1)
                    throw new InvalidDataException("S-57 feature insert requires a new record with RVER=1.");
                chart.ApplyFeatureUpdate(update);
                break;
            case 2:
            case 3:
                if (!exists)
                    throw new InvalidDataException("S-57 feature modify/delete does not identify an existing target.");
                RequireNextVersion(target!.Frid.RecordVersion, identifier.RecordVersion, "FRID");
                if (identifier.UpdateInstruction == 2)
                {
                    chart.ApplyFeatureUpdate(update);
                }
                else
                {
                    var normalized = new FeatureObject(identifier with { UpdateInstruction = 1 }, update.Foid ?? target!.Foid);
                    normalized.AddAttributes(update.Attributes);
                    normalized.AddSpatialReferences(update.SpatialReferences);
                    chart.ApplyFeatureUpdate(normalized);
                }
                break;
            default:
                throw new InvalidDataException($"Unsupported feature update instruction {identifier.UpdateInstruction}.");
        }
    }

    private static void ApplySpatial(ChartDataset chart, SpatialObject update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var identifier = update.Identifier;
        if (identifier.RecordId == 0 || identifier.RecordVersion is < 1 or > 999 ||
            !Enum.IsDefined(identifier.Primitive) || (byte)identifier.Primitive != identifier.RecordName)
            throw new InvalidDataException("S-57 VRID identity or record version is invalid.");

        var key = new SpatialObjectKey(identifier.RecordName, identifier.RecordId);
        var exists = chart.SpatialObjects.TryGetValue(key, out var target);
        switch (identifier.UpdateInstruction)
        {
            case 1:
                if (exists || identifier.RecordVersion != 1)
                    throw new InvalidDataException("S-57 spatial insert requires a new record with RVER=1.");
                chart.ApplySpatialUpdate(update);
                break;
            case 2:
            case 3:
                if (!exists)
                    throw new InvalidDataException("S-57 spatial modify/delete does not identify an existing target.");
                RequireNextVersion(target!.Identifier.RecordVersion, identifier.RecordVersion, "VRID");
                if (identifier.UpdateInstruction == 2)
                {
                    chart.ApplySpatialUpdate(update);
                }
                else
                {
                    chart.ApplySpatialUpdate(update with
                    {
                        Identifier = identifier with { UpdateInstruction = 1 }
                    });
                }
                break;
            default:
                throw new InvalidDataException($"Unsupported spatial update instruction {identifier.UpdateInstruction}.");
        }
    }

    private static void RequireNextVersion(ushort current, ushort update, string field)
    {
        if (current is < 1 or >= 999 || update != current + 1)
            throw new InvalidDataException($"S-57 {field} RVER must be exactly one higher than the target record version.");
    }
}
