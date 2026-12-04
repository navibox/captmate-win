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

public interface IS63SignatureVerifier
{
    void Verify(Stream encryptedCell, Stream signatureFile, string cellName);
}

public sealed class S63ChartLoader(IS63CellDecryptor decryptor, IS63SignatureVerifier signatureVerifier)
{
    private readonly IS63CellDecryptor _decryptor = decryptor ?? throw new ArgumentNullException(nameof(decryptor));
    private readonly IS63SignatureVerifier _signatureVerifier = signatureVerifier ?? throw new ArgumentNullException(nameof(signatureVerifier));

    public ChartDataset Load(Stream encryptedCell, Stream signatureFile, S63Permit permit,
        string hardwareId, string expectedCellName, S63CatalogCellInfo catalogInfo,
        ChartDisplayParameters? inheritedParameters = null, bool isUpdate = false,
        string? expectedDataServerId = null)
    {
        ArgumentNullException.ThrowIfNull(encryptedCell);
        ArgumentNullException.ThrowIfNull(signatureFile);
        ArgumentNullException.ThrowIfNull(catalogInfo);
        if (!string.Equals(catalogInfo.CellName, expectedCellName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("CATALOG.031 cell name does not match the encrypted ENC cell.");
        if (catalogInfo.IsCancelled)
            throw new InvalidDataException($"ENC cell '{expectedCellName}' has been cancelled in CATALOG.031.");
        var validation = S63CellValidator.ValidatePermit(permit, expectedCellName, expectedDataServerId);
        if (!validation.IsValid)
            throw new InvalidDataException(string.Join(Environment.NewLine, validation.Errors));

        using var encryptedCopy = new MemoryStream();
        encryptedCell.CopyTo(encryptedCopy);
        encryptedCopy.Position = 0;
        _signatureVerifier.Verify(encryptedCopy, signatureFile, expectedCellName);
        encryptedCopy.Position = 0;
        using var clearCell = _decryptor.Decrypt(encryptedCopy, permit, hardwareId);
        var chart = new EncChartReader().Read(clearCell, expectedCellName, inheritedParameters);
        chart.Edition = catalogInfo.Edition;
        chart.UpdateNumber = catalogInfo.UpdateNumber;
        if (isUpdate)
        {
            if (chart.Features.Count == 0 && chart.SpatialObjects.Count == 0)
                throw new InvalidDataException("S-63 update cell contains no feature or spatial updates.");
        }
        else
        {
            var chartValidation = EncChartValidator.Validate(chart);
            if (!chartValidation.IsValid)
                throw new InvalidDataException(string.Join(Environment.NewLine, chartValidation.Errors));
        }
        if (!isUpdate)
        {
            var expiry = DateOnly.ParseExact(permit.ExpiryDate, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            var daysRemaining = expiry.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
            if (daysRemaining < 0)
            {
                if (permit.ServiceLevelIndicator == 0)
                    chart.AddSecurityWarning("SSE 15 — Subscription service has expired. Contact the data supplier to renew the licence.");
                chart.AddSecurityWarning($"SSE 25 — The permit for ENC {expectedCellName} has expired. This cell may be out of date and MUST NOT be used for Primary NAVIGATION.");
            }
            else if (permit.ServiceLevelIndicator == 0 && daysRemaining <= 30)
                chart.AddSecurityWarning($"SSE 20 — Subscription service will expire in {daysRemaining} day(s). Contact the data supplier to renew the licence.");
        }
        return chart;
    }
}
