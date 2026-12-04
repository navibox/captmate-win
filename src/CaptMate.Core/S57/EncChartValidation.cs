namespace CaptMate.Core.S57;

public sealed record EncChartValidationReport(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

public static class EncChartValidator
{
    public static EncChartValidationReport Validate(ChartDataset chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (chart.Features.Count == 0)
            errors.Add("The ENC contains no decoded feature records.");
        if (chart.SpatialObjects.Count == 0)
            errors.Add("The ENC contains no decoded spatial records.");
        if (chart.DisplayParameters.CoordinateMultiplier <= 0)
            errors.Add("DSPM coordinate multiplier is invalid.");
        if (chart.DisplayParameters.SoundingMultiplier <= 0)
            errors.Add("DSPM sounding multiplier is invalid.");

        foreach (var feature in chart.Features.Values)
        {
            foreach (var reference in feature.SpatialReferences)
            {
                if (!chart.SpatialObjects.ContainsKey(new SpatialObjectKey(reference.RecordName, reference.RecordId)))
                    warnings.Add($"Feature {feature.Frid.RecordId} references missing spatial record {reference.RecordId}.");
            }
        }

        if (chart.Features.Values.All(f => f.SpatialReferences.Count == 0))
            warnings.Add("No feature-to-spatial references were decoded; chart geometry may be incomplete.");

        return new EncChartValidationReport(errors.Count == 0, errors, warnings);
    }
}

public sealed class S63ChartLoader(IS63CellDecryptor decryptor)
{
    private readonly IS63CellDecryptor _decryptor = decryptor ?? throw new ArgumentNullException(nameof(decryptor));

    public ChartDataset Load(Stream encryptedCell, S63Permit permit, string hardwareId,
        string expectedCellName, DateOnly today)
    {
        var validation = S63CellValidator.ValidatePermit(permit, expectedCellName, today);
        if (!validation.IsValid)
            throw new InvalidDataException(string.Join(Environment.NewLine, validation.Errors));

        using var clearCell = _decryptor.Decrypt(encryptedCell, permit, hardwareId);
        return new EncChartReader().Read(clearCell, expectedCellName);
    }
}
