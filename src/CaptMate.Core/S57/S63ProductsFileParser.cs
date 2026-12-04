namespace CaptMate.Core.S57;

public sealed record S63ProductInfo(
    string CellName,
    DateOnly BaseIssueDate,
    ushort BaseEdition,
    DateOnly? LatestUpdateIssueDate,
    ushort? LatestUpdateNumber,
    ushort BaseCellUpdateNumber,
    bool IsEncrypted,
    bool IsCompressed)
{
    public DateOnly LatestIssueDate => LatestUpdateIssueDate is { } update && update > BaseIssueDate
        ? update : BaseIssueDate;
}

/// <summary>Reads the :ENC section of an S-63 PRODUCTS.TXT file.</summary>
public static class S63ProductsFileParser
{
    public static IReadOnlyDictionary<string, S63ProductInfo> Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var products = new Dictionary<string, S63ProductInfo>(StringComparer.OrdinalIgnoreCase);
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

            var fields = value.Split(',');
            if (fields.Length < 6) throw new InvalidDataException("S-63 product record has too few fields.");
            var fileName = Path.GetFileNameWithoutExtension(fields[0].Trim());
            if (fileName.Length != 8) throw new InvalidDataException("S-63 product cell name must contain eight characters.");
            if (!DateOnly.TryParseExact(fields[1].Trim(), "yyyyMMdd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var baseIssueDate))
                throw new InvalidDataException($"S-63 product '{fileName}' has an invalid base issue date.");
            if (!ushort.TryParse(fields[2].Trim(), out var edition))
                throw new InvalidDataException($"S-63 product '{fileName}' has an invalid edition number.");

            DateOnly? latestUpdateDate = null;
            if (fields.Length > 3 && !string.IsNullOrWhiteSpace(fields[3]))
            {
                if (!DateOnly.TryParseExact(fields[3].Trim(), "yyyyMMdd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var updateDate))
                    throw new InvalidDataException($"S-63 product '{fileName}' has an invalid latest update issue date.");
                latestUpdateDate = updateDate;
            }

            ushort? updateNumber = null;
            if (fields.Length > 4 && ushort.TryParse(fields[4].Trim(), out var number))
                updateNumber = number;

            ushort baseCellUpdateNumber = 0;
            if (fields.Length > 32 && !string.IsNullOrWhiteSpace(fields[32]) &&
                !ushort.TryParse(fields[32].Trim(), out baseCellUpdateNumber))
                throw new InvalidDataException($"S-63 product '{fileName}' has an invalid base cell update number.");

            var compressed = fields.Length > 30 && fields[30].Trim() == "1";
            var encrypted = fields.Length > 31 && fields[31].Trim() == "1";
            products[fileName] = new S63ProductInfo(fileName, baseIssueDate, edition,
                latestUpdateDate, updateNumber, baseCellUpdateNumber, encrypted, compressed);
        }
        return products;
    }
}
