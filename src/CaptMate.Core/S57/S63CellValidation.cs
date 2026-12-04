namespace CaptMate.Core.S57;

public sealed record S63Permit(
    string CellName, string Edition, string UpdateNumber, string ExpiryDate, string? Comment,
    string? EncryptedCellKey1 = null, string? EncryptedCellKey2 = null,
    string? EncryptedChecksum = null, int ServiceLevelIndicator = 0, string? DataServerId = null);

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
    public static S63ValidationResult ValidatePermit(S63Permit permit, string expectedCellName, DateOnly cellIssueDate)
    {
        ArgumentNullException.ThrowIfNull(permit);
        var errors = new List<string>();
        if (!string.Equals(permit.CellName, expectedCellName, StringComparison.OrdinalIgnoreCase))
            errors.Add("Permit cell name does not match the requested ENC cell.");
        if (string.IsNullOrWhiteSpace(permit.Edition))
            errors.Add("Permit edition is missing.");
        if (string.IsNullOrWhiteSpace(permit.UpdateNumber))
            errors.Add("Permit update number is missing.");
        if (permit.ServiceLevelIndicator is not (0 or 1))
            errors.Add("Permit service level indicator must be 0 or 1.");
        foreach (var field in new[] { permit.EncryptedCellKey1, permit.EncryptedCellKey2, permit.EncryptedChecksum })
        {
            if (field is not null && (field.Length != 16 || !field.All(Uri.IsHexDigit)))
                errors.Add("Encrypted cell keys and checksum must each be 16 hexadecimal characters.");
        }
        if (!DateOnly.TryParseExact(permit.ExpiryDate, "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var expiry))
            errors.Add("Permit expiry date must use yyyyMMdd.");
        else if (expiry < cellIssueDate)
            errors.Add("S-63 permit expired before the ENC cell issue date.");
        return errors.Count == 0 ? S63ValidationResult.Success() : new(false, errors);
    }
}

public interface IS63CellDecryptor
{
    Stream Decrypt(Stream encryptedCell, S63Permit permit, string hardwareId);
}
