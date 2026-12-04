using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public sealed record S57UpdateSet(
    S57DataDescriptiveRecord DataDescriptiveRecord,
    S57DataSetIdentification DataSetIdentification,
    S57DataSetStructureInformation DataSetStructureInformation,
    IReadOnlyList<S57FeatureUpdate> FeatureUpdates,
    IReadOnlyList<S57VectorUpdate> VectorUpdates,
    int DataRecordCount);

/// <summary>
/// Reads a binary or ASCII S-57 update interchange file from its DDR through
/// all feature/vector update records. Duplicate target identities and
/// unsupported record classes are rejected before an update can be applied.
/// </summary>
public static class S57UpdateSetReader
{
    private const int MaximumDataRecords = 5_000_000;

    public static S57UpdateSet Read(
        Stream stream,
        S57IdentityEncoding identityEncoding = S57IdentityEncoding.Binary,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57LexicalLevel lexicalLevel = S57LexicalLevel.Level0,
        bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!Enum.IsDefined(identityEncoding))
            throw new ArgumentOutOfRangeException(nameof(identityEncoding));
        if (!Enum.IsDefined(pointerEncoding))
            throw new ArgumentOutOfRangeException(nameof(pointerEncoding));
        if (!Enum.IsDefined(attributeEncoding))
            throw new ArgumentOutOfRangeException(nameof(attributeEncoding));
        if (!Enum.IsDefined(lexicalLevel))
            throw new ArgumentOutOfRangeException(nameof(lexicalLevel));
        var binary = identityEncoding == S57IdentityEncoding.Binary;
        if (binary != (pointerEncoding == S57PointerEncoding.Binary) ||
            binary != (attributeEncoding == S57AttributeEncoding.Binary))
            throw new ArgumentException("S-57 update-set identity, pointer and attribute encodings must be consistent.");

        using var reader = new Iso8211Reader(stream, leaveOpen);
        var first = reader.ReadNext() ??
            throw new Iso8211Exception("S-57 update set is empty; a DDR is required.");
        var ddr = S57DataDescriptiveRecordReader.Read(first);
        var generalRecord = reader.ReadNext() ??
            throw new Iso8211Exception("S-57 update set is missing its dataset-general-information record.");
        var generalData = S57DataRecordReader.Read(generalRecord, ddr);
        var generalIdentity = ReadRecordIdentity(generalData.RecordIdentifier, identityEncoding);
        if (generalIdentity.Name != 10)
            throw new Iso8211Exception("The first S-57 update data record must be the dataset-general-information record (RCNM 10).");
        var dsidField = generalData.FindFields("DSID").SingleOrDefault() ??
            throw new Iso8211Exception("S-57 update dataset-general-information record is missing DSID.");
        var dssiField = generalData.FindFields("DSSI").SingleOrDefault() ??
            throw new Iso8211Exception("S-57 update dataset-general-information record is missing DSSI.");
        if (generalData.FindFields("DSID").Count != 1 || generalData.FindFields("DSSI").Count != 1)
            throw new Iso8211Exception("S-57 update dataset-general-information record must contain exactly one DSID and one DSSI.");
        var dataSetIdentification = S57DataSetMetadataReader.ReadIdentification(dsidField);
        var dataSetStructure = S57DataSetMetadataReader.ReadStructure(dssiField);
        if (dataSetIdentification.RecordId != generalIdentity.Id ||
            dataSetIdentification.ExchangePurpose != S57ExchangePurpose.Revision ||
            dataSetIdentification.ApplicationProfile != 2)
            throw new Iso8211Exception("S-57 update metadata must identify a revision using the ER application profile.");

        var featureUpdates = new List<S57FeatureUpdate>();
        var vectorUpdates = new List<S57VectorUpdate>();
        var identities = new HashSet<(int Name, long Id)>();
        var count = 0;

        while (reader.ReadNext() is { } isoRecord)
        {
            if (++count > MaximumDataRecords)
                throw new Iso8211Exception($"S-57 update set exceeds the supported limit of {MaximumDataRecords} records.");
            var raw = S57DataRecordReader.Read(isoRecord, ddr);
            var identity = ReadRecordIdentity(raw.RecordIdentifier, identityEncoding);
            if (!identities.Add(identity))
                throw new Iso8211Exception($"S-57 update set contains duplicate target record {identity.Name}/{identity.Id}.");

            switch (identity.Name)
            {
                case 100:
                    featureUpdates.Add(S57FeatureUpdateReader.Read(
                        raw, ddr, identityEncoding, attributeEncoding,
                        pointerEncoding, lexicalLevel));
                    break;
                case 110 or 120 or 130 or 140:
                    vectorUpdates.Add(S57VectorUpdateReader.Read(
                        raw, ddr, pointerEncoding, attributeEncoding, lexicalLevel));
                    break;
                default:
                    throw new NotSupportedException($"S-57 update record class {identity.Name} is not supported.");
            }
        }

        return new S57UpdateSet(ddr, dataSetIdentification, dataSetStructure,
            featureUpdates, vectorUpdates, count);
    }

    public static S57ExchangeSet Apply(
        Stream updateStream,
        S57ExchangeSet baseCell,
        S57IdentityEncoding identityEncoding = S57IdentityEncoding.Binary,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57LexicalLevel lexicalLevel = S57LexicalLevel.Level0,
        bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(baseCell);
        var updateSet = Read(updateStream, identityEncoding, pointerEncoding,
            attributeEncoding, lexicalLevel, leaveOpen);
        ValidateUpdateSequence(baseCell.DataSetIdentification, updateSet.DataSetIdentification);
        var updated = S57UpdateTransaction.Apply(baseCell,
            updateSet.FeatureUpdates, updateSet.VectorUpdates);
        return updated with
        {
            DataSetIdentification = baseCell.DataSetIdentification with
            {
                UpdateNumber = updateSet.DataSetIdentification.UpdateNumber,
                UpdateApplicationDate = updateSet.DataSetIdentification.UpdateApplicationDate,
                IssueDate = updateSet.DataSetIdentification.IssueDate
            }
        };
    }


    private static void ValidateUpdateSequence(
        S57DataSetIdentification baseDataSet, S57DataSetIdentification updateDataSet)
    {
        if (!string.Equals(baseDataSet.DataSetName, updateDataSet.DataSetName, StringComparison.OrdinalIgnoreCase))
            throw new Iso8211Exception("S-57 update DSNM does not match the base-cell dataset name.");
        if (!string.Equals(baseDataSet.EditionNumber, updateDataSet.EditionNumber, StringComparison.Ordinal))
            throw new Iso8211Exception("S-57 update EDTN does not match the base-cell edition.");
        if (baseDataSet.IntendedUsage != updateDataSet.IntendedUsage ||
            baseDataSet.ProductSpecification != updateDataSet.ProductSpecification ||
            !string.Equals(baseDataSet.ProductSpecificationEdition, updateDataSet.ProductSpecificationEdition, StringComparison.Ordinal))
            throw new Iso8211Exception("S-57 update metadata does not match the base-cell product profile.");
        if (updateDataSet.UpdateNumber != checked(baseDataSet.UpdateNumber + 1))
            throw new Iso8211Exception($"S-57 update UPDN must be exactly {baseDataSet.UpdateNumber + 1} after base/update number {baseDataSet.UpdateNumber}.");
        if (updateDataSet.IssueDate < baseDataSet.IssueDate)
            throw new Iso8211Exception("S-57 update ISDT must not precede the base-cell issue date.");
        if (baseDataSet.UpdateApplicationDate is DateOnly previousApplicationDate &&
            updateDataSet.UpdateApplicationDate is DateOnly nextApplicationDate &&
            nextApplicationDate < previousApplicationDate)
            throw new Iso8211Exception("S-57 update UADT must not precede the previous update application date.");
    }

    private static (int Name, long Id) ReadRecordIdentity(
        Iso8211Field field, S57IdentityEncoding encoding)
    {
        if (field.Tag != "0001")
            throw new Iso8211Exception("S-57 update record must begin with 0001.");
        if (encoding == S57IdentityEncoding.Binary)
        {
            if (field.Data.Length != 5)
                throw new Iso8211Exception("Binary S-57 update 0001 must contain five bytes.");
            var name = field.Data[0];
            var id = BinaryPrimitives.ReadUInt32LittleEndian(field.Data.AsSpan(1, 4));
            if (name is not (10 or 100 or 110 or 120 or 130 or 140) || id is 0 or uint.MaxValue)
                throw new Iso8211Exception("Binary S-57 update 0001 contains an invalid RCNM/RCID.");
            return (name, id);
        }

        if (field.Data.Length != 12)
            throw new Iso8211Exception("ASCII S-57 update 0001 must contain 12 characters.");
        var nameText = Encoding.ASCII.GetString(field.Data, 0, 2);
        var asciiNameCode = nameText switch
        {
            "DS" => 10, "FE" => 100, "VI" => 110, "VC" => 120, "VE" => 130, "VF" => 140,
            _ => throw new Iso8211Exception($"ASCII S-57 update 0001 has unsupported RCNM '{nameText}'.")
        };
        if (!uint.TryParse(Encoding.ASCII.GetString(field.Data, 2, 10),
            NumberStyles.None, CultureInfo.InvariantCulture, out var recordId) ||
            recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("ASCII S-57 update 0001 contains an invalid RCID.");
        return (asciiNameCode, recordId);
    }
}
