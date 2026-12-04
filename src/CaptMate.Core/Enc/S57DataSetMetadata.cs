using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public enum S57ExchangePurpose
{
    NewDataset = 1,
    Revision = 2
}

public sealed record S57DataSetIdentification(
    long RecordId,
    S57ExchangePurpose ExchangePurpose,
    int IntendedUsage,
    string DataSetName,
    string EditionNumber,
    int UpdateNumber,
    DateOnly? UpdateApplicationDate,
    DateOnly IssueDate,
    string StandardEdition,
    int ProductSpecification,
    string ProductSpecificationDescription,
    string ProductSpecificationEdition,
    int ApplicationProfile,
    int ProducingAgency,
    string Comment);

public sealed record S57DataSetStructureInformation(
    int DataStructure,
    int AttributeLexicalLevel,
    int NationalAttributeLexicalLevel,
    uint MetaRecordCount,
    uint CartographicRecordCount,
    uint GeoRecordCount,
    uint CollectionRecordCount,
    uint IsolatedNodeRecordCount,
    uint ConnectedNodeRecordCount,
    uint EdgeRecordCount,
    uint FaceRecordCount);

/// <summary>
/// Reads the binary DSID and DSSI fields in the S-57 ENC application profiles.
/// Binary integers use ISO 8211 little-endian encodings; variable ASCII
/// subfields are separated by unit terminators.
/// </summary>
public static class S57DataSetMetadataReader
{
    private const byte UnitTerminator = 0x1F;

    public static S57DataSetIdentification ReadIdentification(Iso8211Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "DSID")
            throw new ArgumentException("Expected a DSID field.", nameof(field));

        var data = field.Data.AsSpan();
        var offset = 0;
        var recordName = ReadByte(data, ref offset, "DSID RCNM");
        var recordId = ReadUInt32(data, ref offset, "DSID RCID");
        var exchangePurpose = ReadByte(data, ref offset, "DSID EXPP");
        var intendedUsage = ReadByte(data, ref offset, "DSID INTU");

        if (recordName != 10 || recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("DSID must identify the dataset-general-information record (RCNM 10) with a valid RCID.");
        if (exchangePurpose is not (1 or 2))
            throw new Iso8211Exception($"DSID EXPP value {exchangePurpose} is not supported.");
        if (intendedUsage is < 1 or > 6)
            throw new Iso8211Exception($"DSID INTU value {intendedUsage} is outside the ENC range 1–6.");

        var dataSetName = ReadVariableText(data, ref offset, "DSID DSNM");
        var edition = ReadVariableText(data, ref offset, "DSID EDTN");
        var updateText = ReadVariableText(data, ref offset, "DSID UPDN");
        var updateDateText = ReadFixedText(data, ref offset, 8, "DSID UADT");
        var issueDateText = ReadFixedText(data, ref offset, 8, "DSID ISDT");
        var standardEdition = ReadFixedText(data, ref offset, 4, "DSID STED");
        var productSpecification = ReadByte(data, ref offset, "DSID PRSP");
        var productDescription = ReadVariableText(data, ref offset, "DSID PSDN");
        var productEdition = ReadVariableText(data, ref offset, "DSID PRED");
        var applicationProfile = ReadByte(data, ref offset, "DSID PROF");
        var producingAgency = ReadUInt16(data, ref offset, "DSID AGEN");
        var comment = ReadTrailingText(data, ref offset, "DSID COMT");

        if (offset != data.Length)
            throw new Iso8211Exception("DSID contains unexpected trailing bytes.");
        if (string.IsNullOrWhiteSpace(dataSetName) || dataSetName.Contains('/') ||
            dataSetName.Contains('\\') || dataSetName.Contains("..", StringComparison.Ordinal))
            throw new Iso8211Exception("DSID DSNM must be a non-empty dataset filename without a path.");
        if (string.IsNullOrWhiteSpace(edition) || string.IsNullOrWhiteSpace(updateText) ||
            string.IsNullOrWhiteSpace(issueDateText) || standardEdition != "03.1" ||
            productSpecification != 1 || productEdition != "2.0" ||
            applicationProfile is not (1 or 2))
            throw new Iso8211Exception("DSID contains missing or unsupported ENC product metadata.");

        if (!int.TryParse(edition, NumberStyles.None, CultureInfo.InvariantCulture, out var editionNumber) ||
            editionNumber <= 0)
            throw new Iso8211Exception("DSID EDTN must be a positive numeric edition number.");
        if (!int.TryParse(updateText, NumberStyles.None, CultureInfo.InvariantCulture, out var updateNumber) ||
            updateNumber < 0)
            throw new Iso8211Exception("DSID UPDN must be a non-negative numeric update number.");
        if (!DateOnly.TryParseExact(issueDateText, "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var issueDate))
            throw new Iso8211Exception("DSID ISDT must be a valid YYYYMMDD date.");

        DateOnly? updateDate = null;
        if (!string.IsNullOrEmpty(updateDateText))
        {
            if (!DateOnly.TryParseExact(updateDateText, "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedUpdateDate))
                throw new Iso8211Exception("DSID UADT must be empty or a valid YYYYMMDD date.");
            updateDate = parsedUpdateDate;
        }

        if (exchangePurpose == (byte)S57ExchangePurpose.NewDataset && updateNumber != 0)
            throw new Iso8211Exception("A new S-57 dataset must have DSID UPDN equal to zero.");
        if (exchangePurpose == (byte)S57ExchangePurpose.Revision && updateNumber == 0)
            throw new Iso8211Exception("An S-57 revision must have a positive DSID UPDN.");

        return new S57DataSetIdentification((long)recordId,
            (S57ExchangePurpose)exchangePurpose, intendedUsage, dataSetName,
            edition, updateNumber, updateDate, issueDate, standardEdition,
            productSpecification, productDescription, productEdition,
            applicationProfile, producingAgency, comment);
    }

    public static S57DataSetStructureInformation ReadStructure(Iso8211Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Tag != "DSSI")
            throw new ArgumentException("Expected a DSSI field.", nameof(field));
        var data = field.Data.AsSpan();
        const int expectedLength = 3 + 8 * 4;
        if (data.Length != expectedLength)
            throw new Iso8211Exception($"Binary DSSI must contain exactly {expectedLength} bytes.");

        var offset = 0;
        var structure = ReadByte(data, ref offset, "DSSI DSTR");
        var attributeLevel = ReadByte(data, ref offset, "DSSI AALL");
        var nationalLevel = ReadByte(data, ref offset, "DSSI NALL");
        var result = new S57DataSetStructureInformation(
            structure, attributeLevel, nationalLevel,
            ReadUInt32(data, ref offset, "DSSI NOMR"),
            ReadUInt32(data, ref offset, "DSSI NOCR"),
            ReadUInt32(data, ref offset, "DSSI NOGR"),
            ReadUInt32(data, ref offset, "DSSI NOLR"),
            ReadUInt32(data, ref offset, "DSSI NOIN"),
            ReadUInt32(data, ref offset, "DSSI NOCN"),
            ReadUInt32(data, ref offset, "DSSI NOED"),
            ReadUInt32(data, ref offset, "DSSI NOFA"));

        if (structure != 2)
            throw new Iso8211Exception("ENC DSSI DSTR must identify chain-node topology (2).");
        if (attributeLevel is > 1 || nationalLevel is > 2)
            throw new Iso8211Exception("DSSI lexical-level values are outside the S-57 ENC ranges.");
        if (result.CartographicRecordCount != 0 || result.FaceRecordCount != 0)
            throw new Iso8211Exception("ENC chain-node structure does not permit cartographic or face records.");
        return result;
    }

    private static byte ReadByte(ReadOnlySpan<byte> data, ref int offset, string name)
    {
        if (offset >= data.Length) throw new Iso8211Exception($"{name} is truncated.");
        return data[offset++];
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, ref int offset, string name)
    {
        if (offset + 2 > data.Length) throw new Iso8211Exception($"{name} is truncated.");
        var value = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
        offset += 2;
        return value;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> data, ref int offset, string name)
    {
        if (offset + 4 > data.Length) throw new Iso8211Exception($"{name} is truncated.");
        var value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static string ReadVariableText(ReadOnlySpan<byte> data, ref int offset, string name)
    {
        var remaining = data[offset..];
        var delimiter = remaining.IndexOf(UnitTerminator);
        if (delimiter < 0) throw new Iso8211Exception($"{name} is missing its unit terminator.");
        var value = DecodeText(remaining[..delimiter], name);
        offset += delimiter + 1;
        return value;
    }

    private static string ReadFixedText(ReadOnlySpan<byte> data, ref int offset, int length, string name)
    {
        if (offset + length > data.Length) throw new Iso8211Exception($"{name} is truncated.");
        var value = DecodeText(data.Slice(offset, length), name);
        offset += length;
        return value;
    }

    private static string ReadTrailingText(ReadOnlySpan<byte> data, ref int offset, string name)
    {
        var value = DecodeText(data[offset..], name);
        offset = data.Length;
        return value;
    }

    private static string DecodeText(ReadOnlySpan<byte> bytes, string name)
    {
        foreach (var value in bytes)
            if (value < 0x20 || value > 0x7E)
                throw new Iso8211Exception($"{name} contains non-printable or non-ASCII bytes.");
        return Encoding.ASCII.GetString(bytes).TrimEnd();
    }
}
