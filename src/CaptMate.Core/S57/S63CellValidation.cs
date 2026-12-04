namespace CaptMate.Core.S57;

public sealed record S63Permit(string CellName, string Edition, string UpdateNumber, string ExpiryDate, string? Comment);

public sealed record S63ValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static S63ValidationResult Success() => new(true, Array.Empty<string>());
    public static S63ValidationResult Failure(params string[] errors) => new(false, errors);
}

/// <summary>
/// Validates permit metadata and provides the boundary for an authorized S-63 decryptor.
/// Cryptographic cell decryption is intentionally delegated; no plaintext or key material is fabricated.
/// </summary>
public static class S63CellValidator
{
    public static S63ValidationResult ValidatePermit(S63Permit permit, string expectedCellName, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(permit);
        var errors = new List<string>();
        if (!string.Equals(permit.CellName, expectedCellName, StringComparison.OrdinalIgnoreCase))
            errors.Add("Permit cell name does not match the requested ENC cell.");
        if (string.IsNullOrWhiteSpace(permit.Edition))
            errors.Add("Permit edition is missing.");
        if (string.IsNullOrWhiteSpace(permit.UpdateNumber))
            errors.Add("Permit update number is missing.");
        if (!DateOnly.TryParseExact(permit.ExpiryDate, "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var expiry))
            errors.Add("Permit expiry date must use yyyyMMdd.");
        else if (expiry < today)
            errors.Add("S-63 permit has expired.");
        return errors.Count == 0 ? S63ValidationResult.Success() : new(false, errors);
    }
}

public interface IS63CellDecryptor
{
    Stream Decrypt(Stream encryptedCell, S63Permit permit, string hardwareId);
}
