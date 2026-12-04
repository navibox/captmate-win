using System.Globalization;
using System.Text;
using CaptMate.Core.Iso8211;

namespace CaptMate.Core.S57;

public sealed record S63CatalogCellInfo(
    string FileName,
    string CellName,
    ushort Edition,
    ushort UpdateNumber,
    DateOnly? UpdateApplicationDate,
    DateOnly IssueDate)
{
    public bool IsCancelled => Edition == 0;
}

/// <summary>Reads CATD-COMT DSID metadata from S-63 CATALOG.031 ISO 8211 records.</summary>
public static class S63CatalogFileParser
{
    public static IReadOnlyDictionary<string, S63CatalogCellInfo> Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var result = new Dictionary<string, S63CatalogCellInfo>(StringComparer.OrdinalIgnoreCase);
        var reader = new Iso8211Reader();
        foreach (var record in reader.ReadRecords(stream))
        {
            if (record.LeaderIdentifier == 'L')
                continue;
            if (!record.TryGetField("CATD", out var catd))
                continue;
            var subfields = SplitSubfields(catd.Span);
            if (subfields.Count < 5)
                throw new InvalidDataException("CATD record does not contain FILE, LFIL, VOLM, IMPL and COMT subfields.");

            var fileName = subfields[0];
            var comment = subfields[^1];
            var cell = ParseComment(fileName, comment);
            if (!result.TryAdd(cell.FileName, cell))
                throw new InvalidDataException($"CATALOG.031 contains duplicate cell entry '{cell.FileName}'.");
        }
        return result;
    }

    public static S63CatalogCellInfo ParseComment(string fileName, string comment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(comment);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in comment.Trim().TrimEnd(';').Split(','))
        {
            var separator = item.IndexOf('=');
            if (separator <= 0) throw new InvalidDataException("CATD-COMT contains a malformed DSID key/value pair.");
            var key = item[..separator].Trim();
            var value = item[(separator + 1)..].Trim();
            if (!values.TryAdd(key, value))
                throw new InvalidDataException($"CATD-COMT contains duplicate DSID key '{key}'.");
        }

        if (!values.TryGetValue("VERSION", out var version) || version != "1.0")
            throw new InvalidDataException("CATD-COMT VERSION must be 1.0.");
        if (!values.TryGetValue("EDTN", out var editionText) ||
            !ushort.TryParse(editionText, NumberStyles.None, CultureInfo.InvariantCulture, out var edition))
            throw new InvalidDataException("CATD-COMT EDTN is missing or invalid.");
        if (!values.TryGetValue("UPDN", out var updateText) ||
            !ushort.TryParse(updateText, NumberStyles.None, CultureInfo.InvariantCulture, out var update))
            throw new InvalidDataException("CATD-COMT UPDN is missing or invalid.");
        if (!values.TryGetValue("ISDT", out var issueText) ||
            !DateOnly.TryParseExact(issueText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issueDate))
            throw new InvalidDataException("CATD-COMT ISDT is missing or invalid.");

        DateOnly? updateApplicationDate = null;
        if (values.TryGetValue("UADT", out var updateApplicationText))
        {
            if (!DateOnly.TryParseExact(updateApplicationText, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsedUpdateDate))
                throw new InvalidDataException("CATD-COMT UADT is invalid.");
            updateApplicationDate = parsedUpdateDate;
        }

        if (updateApplicationDate is { } applied && applied > issueDate)
            throw new InvalidDataException("CATD-COMT UADT cannot be later than ISDT.");

        var normalizedFileName = Path.GetFileName(fileName.Trim());
        var extension = Path.GetExtension(normalizedFileName);
        if (extension.Equals(".000", StringComparison.OrdinalIgnoreCase) && updateApplicationDate is null)
            throw new InvalidDataException("Base cell CATD-COMT must contain UADT.");
        if (!extension.Equals(".000", StringComparison.OrdinalIgnoreCase) && updateApplicationDate is not null)
            throw new InvalidDataException("Update cell CATD-COMT must not contain UADT.");
        var cellName = Path.GetFileNameWithoutExtension(normalizedFileName);
        if (cellName.Length != 8)
            throw new InvalidDataException($"CATD file name '{normalizedFileName}' is not an eight-character ENC cell name.");
        return new S63CatalogCellInfo(normalizedFileName, cellName, edition, update,
            updateApplicationDate, issueDate);
    }

    private static IReadOnlyList<string> SplitSubfields(ReadOnlySpan<byte> field)
    {
        if (field.Length < 5)
            throw new InvalidDataException("CATD field is shorter than RCNM and RCID.");
        var values = new List<string>();
        var remaining = field[5..];
        while (!remaining.IsEmpty)
        {
            var delimiter = remaining.IndexOf((byte)0x1F);
            if (delimiter < 0)
            {
                values.Add(Encoding.ASCII.GetString(remaining));
                break;
            }
            values.Add(Encoding.ASCII.GetString(remaining[..delimiter]));
            remaining = remaining[(delimiter + 1)..];
        }
        return values;
    }
}
