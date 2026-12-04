namespace CaptMate.Core.Enc;

public sealed record S57UnclassifiedRecord(
    int RecordNameCode, long RecordId, S57DataRecord Record);

public sealed record S57ExchangeSet(
    S57DataDescriptiveRecord DataDescriptiveRecord,
    S57DataSetIdentification DataSetIdentification,
    S57DataSetStructureInformation DataSetStructureInformation,
    S57DataSetParameters DataSetParameters,
    IReadOnlyList<S57FeatureObject> Features,
    IReadOnlyList<S57VectorRecord> SpatialRecords,
    IReadOnlyList<S57UnclassifiedRecord> UnclassifiedRecords,
    int DataRecordCount);

/// <summary>
/// Imports the supported binary S-57 base-cell subset from an ISO 8211 stream.
/// The stream must begin with its DDR. Feature, vector and DSPM records are
/// decoded and linked; unknown record classes are preserved raw. Update
/// instructions are rejected here and must be processed by a separate update
/// transaction, never silently mixed into a base-cell import.
/// </summary>
public static class S57ExchangeSetReader
{
    private const int MaximumDataRecords = 5_000_000;

    public static S57ExchangeSet Read(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new Iso8211Reader(stream, leaveOpen);
        var first = reader.ReadNext() ??
            throw new Iso8211Exception("S-57 exchange set is empty; a DDR is required.");
        var ddr = S57DataDescriptiveRecordReader.Read(first);

        var generalRecord = reader.ReadNext() ??
            throw new Iso8211Exception("S-57 exchange set is missing its dataset-general-information record.");
        var generalData = S57DataRecordReader.Read(generalRecord, ddr);
        var generalIdentity = ReadRecordNameAndId(generalData.RecordIdentifier.Data);
        if (generalIdentity.Name != 10)
            throw new Iso8211Exception("The first S-57 data record must be the dataset-general-information record (RCNM 10).");
        var dsidField = generalData.FindFields("DSID").SingleOrDefault() ??
            throw new Iso8211Exception("S-57 dataset-general-information record is missing DSID.");
        var dssiField = generalData.FindFields("DSSI").SingleOrDefault() ??
            throw new Iso8211Exception("S-57 dataset-general-information record is missing DSSI.");
        if (generalData.Fields.Count != 3 ||
            generalData.FindFields("DSID").Count != 1 || generalData.FindFields("DSSI").Count != 1)
            throw new Iso8211Exception("S-57 dataset-general-information record must contain exactly one DSID and one DSSI.");
        var dataSetIdentification = S57DataSetMetadataReader.ReadIdentification(dsidField);
        var dataSetStructure = S57DataSetMetadataReader.ReadStructure(dssiField);
        if (dataSetIdentification.RecordId != generalIdentity.Id)
            throw new Iso8211Exception("DSID RCID does not match the 0001 record identifier.");
        if (dataSetIdentification.ExchangePurpose != S57ExchangePurpose.NewDataset ||
            dataSetIdentification.ApplicationProfile != 1)
            throw new Iso8211Exception("A base-cell exchange set must use the EN profile and new-dataset exchange purpose.");

        var features = new List<S57FeatureObject>();
        var spatial = new List<S57VectorRecord>();
        var unclassified = new List<S57UnclassifiedRecord>();
        S57DataSetParameters? parameters = null;
        var recordCount = 1;
        var identities = new HashSet<(int Name, long Id)> { generalIdentity };
        var featureIdentifiers = new HashSet<(string Agency, long FeatureId, int Subdivision)>();

        while (reader.ReadNext() is { } isoRecord)
        {
            if (++recordCount > MaximumDataRecords)
                throw new Iso8211Exception($"S-57 exchange set exceeds the supported limit of {MaximumDataRecords} data records.");
            var raw = S57DataRecordReader.Read(isoRecord, ddr);
            var identity = ReadRecordNameAndId(raw.RecordIdentifier.Data);
            if (!identities.Add(identity))
                throw new Iso8211Exception($"S-57 exchange set contains duplicate record identity {identity.Name}/{identity.Id}.");

            switch (identity.Name)
            {
                case 20: // DSPM dataset parameters
                    if (parameters is not null)
                        throw new Iso8211Exception("S-57 exchange set contains more than one DSPM record.");
                    parameters = S57DataSetParametersReader.Read(
                        raw.FindFields("DSPM").SingleOrDefault() ??
                        throw new Iso8211Exception("S-57 dataset-parameter record is missing DSPM."));
                    if (parameters.RecordId != identity.Id)
                        throw new Iso8211Exception("S-57 DSPM RCID does not match its 0001 record identifier.");
                    break;

                case 100: // FE feature record
                    var feature = S57FeatureObjectReader.Read(raw);
                    if (feature.FeatureRecordIdentifier.UpdateInstruction != S57RecordUpdateInstruction.Insert)
                        throw new NotSupportedException("S-57 update records cannot be imported as base-cell records; use the update transaction workflow.");
                    var featureIdentifier = feature.FeatureIdentifier;
                    if (!featureIdentifiers.Add((featureIdentifier.AgencyCode,
                        featureIdentifier.FeatureId, featureIdentifier.SubdivisionCode)))
                        throw new Iso8211Exception("S-57 exchange set contains duplicate FOID global feature identity.");
                    features.Add(feature);
                    break;

                case 110 or 120 or 130 or 140: // VI/VC/VE/VF spatial records
                    var vector = S57VectorRecordReader.Read(raw);
                    if (vector.Identifier.RecordNameCode != identity.Name ||
                        vector.Identifier.RecordId != identity.Id)
                        throw new Iso8211Exception("S-57 VRID identity does not match the 0001 record identifier.");
                    if (vector.Identifier.UpdateInstruction != S57RecordUpdateInstruction.Insert)
                        throw new NotSupportedException("S-57 update records cannot be imported as base-cell records; use the update transaction workflow.");
                    spatial.Add(vector);
                    break;

                default:
                    unclassified.Add(new S57UnclassifiedRecord(identity.Name, identity.Id, raw));
                    break;
            }
        }

        if (parameters is null)
            throw new Iso8211Exception("S-57 exchange set is missing its required DSPM dataset-parameter record.");

        // Validate every feature-to-spatial reference before exposing the cell.
        var spatialStore = new S57VectorRecordStore(spatial);
        foreach (var feature in features)
            foreach (var pointer in feature.SpatialPointers)
                _ = spatialStore.Get(pointer.Target);

        return new S57ExchangeSet(ddr, dataSetIdentification, dataSetStructure,
            parameters, features, spatial, unclassified, recordCount);
    }

    private static (int Name, long Id) ReadRecordNameAndId(byte[] data)
    {
        if (data.Length != 5)
            throw new Iso8211Exception("Binary S-57 0001 must contain exactly five bytes.");
        var name = data[0];
        var id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1, 4));
        if (name is 0 or 255 || id is 0 or uint.MaxValue)
            throw new Iso8211Exception("S-57 0001 contains an unsupported record name or invalid RCID.");
        return (name, id);
    }
}
