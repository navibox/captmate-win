namespace CaptMate.Core.S57;

public static class S63SignatureFileName
{
    public static string FromCellFileName(string cellFileName)
    {
        var name = Path.GetFileName(cellFileName);
        var extension = Path.GetExtension(name);
        var baseName = Path.GetFileNameWithoutExtension(name);
        if (baseName.Length != 8 || extension.Length == 0 ||
            baseName[2] is < '1' or > '6')
            throw new InvalidDataException("S-63 ENC filename must follow the eight-character S-57 cell naming convention.");

        var chars = baseName.ToCharArray();
        chars[2] = (char)('I' + (chars[2] - '1'));
        return new string(chars) + extension;
    }
}
