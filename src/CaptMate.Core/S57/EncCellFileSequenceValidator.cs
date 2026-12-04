namespace CaptMate.Core.S57;

/// <summary>Validates that selected ENC files form one base cell followed by contiguous updates.</summary>
public static class EncCellFileSequenceValidator
{
    public static IReadOnlyList<string> ValidateAndOrder(IEnumerable<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var files = filePaths.ToArray();
        if (files.Length == 0)
            throw new InvalidDataException("Select an ENC base cell.");

        var ordered = files
            .OrderBy(Path.GetExtension, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (!string.Equals(Path.GetExtension(ordered[0]), ".000", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The selected ENC files must include the base .000 cell.");

        var baseName = Path.GetFileNameWithoutExtension(ordered[0]);
        if (string.IsNullOrWhiteSpace(baseName))
            throw new InvalidDataException("The ENC base cell filename is invalid.");

        for (var index = 0; index < ordered.Length; index++)
        {
            var path = ordered[index];
            var extension = Path.GetExtension(path);
            var name = Path.GetFileNameWithoutExtension(path);
            if (!string.Equals(name, baseName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("All selected ENC cells must belong to the same cell name.");

            if (index == 0)
                continue;

            if (extension.Length != 4 || extension[0] != '.' ||
                !int.TryParse(extension.AsSpan(1), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var updateNumber) ||
                updateNumber != index)
                throw new InvalidDataException("ENC updates must be selected as a contiguous sequence starting at .001.");
        }

        return ordered;
    }
}
