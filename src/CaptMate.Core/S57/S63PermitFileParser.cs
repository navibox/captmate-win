namespace CaptMate.Core.S57;

/// <summary>Parses official S-63 PERMIT.TXT files, including the :ENC cell permit section.</summary>
public static class S63PermitFileParser
{
    public static IReadOnlyList<S63Permit> Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var permits = new List<S63Permit>();
        var inEncSection = false;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var value = line.Trim();
            if (value.Length == 0) continue;
            if (value.StartsWith(':'))
            {
                inEncSection = value.Equals(":ENC", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inEncSection) continue;

            var fields = value.Split(',', 5);
            if (fields.Length < 2)
                throw new InvalidDataException("S-63 permit record is missing its service level indicator.");

            var cellPermit = fields[0].Trim();
            if (cellPermit.Length != 64 || !cellPermit.All(Uri.IsHexDigit) &&
                !cellPermit[..8].All(char.IsLetterOrDigit))
                throw new InvalidDataException("S-63 cell permit must contain a 64-character cell key record.");

            if (!int.TryParse(fields[1].Trim(), out var serviceLevel) || serviceLevel is not (0 or 1))
                throw new InvalidDataException("S-63 service level indicator must be 0 or 1.");

            var cellName = cellPermit[..8];
            var expiry = cellPermit.Substring(8, 8);
            if (!DateOnly.TryParseExact(expiry, "yyyyMMdd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _))
                throw new InvalidDataException($"S-63 permit '{cellName}' has an invalid expiry date.");

            var eck1 = cellPermit.Substring(16, 16);
            var eck2 = cellPermit.Substring(32, 16);
            var checksum = cellPermit.Substring(48, 16);
            if (!eck1.All(Uri.IsHexDigit) || !eck2.All(Uri.IsHexDigit) || !checksum.All(Uri.IsHexDigit))
                throw new InvalidDataException($"S-63 permit '{cellName}' contains invalid hexadecimal data.");

            var edition = fields.Length > 2 ? fields[2].Trim() : string.Empty;
            var serverId = fields.Length > 3 ? fields[3].Trim() : string.Empty;
            var comment = fields.Length > 4 ? fields[4].Trim() : null;
            permits.Add(new S63Permit(cellName, edition, serviceLevel.ToString(),
                expiry, comment, eck1, eck2, checksum, serviceLevel, serverId));
        }
        return permits;
    }
}
