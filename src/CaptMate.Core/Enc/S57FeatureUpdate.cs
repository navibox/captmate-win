namespace CaptMate.Core.Enc;

public sealed record S57FeatureUpdate(
    S57RecordIdentity RecordIdentifier,
    S57FeatureRecordIdentifier FeatureRecordIdentifier,
    S57FeatureObject? InsertedFeature,
    IReadOnlyList<S57AttributeUpdate> AttributeUpdates,
    S57IndexedUpdateControl? SpatialPointerControl,
    IReadOnlyList<S57FeatureSpatialPointer> SpatialPointerUpdates)
{
    public S57IndexedUpdateControl? FeaturePointerControl { get; init; }
    public IReadOnlyList<S57FeatureFeaturePointer> FeaturePointerUpdates { get; init; } =
        Array.Empty<S57FeatureFeaturePointer>();
}

/// <summary>
/// Parses one schema-validated FE update record. Insert, delete and modify
/// operations are kept distinct; unsupported fields are rejected instead of
/// being silently ignored.
/// </summary>
public static class S57FeatureUpdateReader
{
    private static readonly HashSet<string> ModifyFields =
        new(StringComparer.Ordinal)
        {
            "0001", "FRID", "ATTF", "NATF", "FSPC", "FSPT", "FFPC", "FFPT"
        };

    public static S57FeatureUpdate Read(
        S57DataRecord raw,
        S57DataDescriptiveRecord ddr,
        S57IdentityEncoding identityEncoding = S57IdentityEncoding.Binary,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary,
        S57LexicalLevel lexicalLevel = S57LexicalLevel.Level0)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(ddr);
        var decoded = S57RawFeatureIdentityReader.DecodeFeatureRecordIdentity(raw, identityEncoding);
        var recordIdentity = S57RecordIdentityReader.Read(decoded);
        var frid = S57FeatureIdentityReader.ReadFrid(decoded);
        if (recordIdentity.RecordName != "FE" || frid.RecordName != "FE" ||
            recordIdentity.RecordId != frid.RecordId)
            throw new Iso8211Exception("S-57 feature update 0001 and FRID identities must identify the same FE record.");

        if (frid.UpdateInstruction == S57RecordUpdateInstruction.Insert)
        {
            var feature = S57FeatureObjectReader.Read(raw,
                identityEncoding, attributeEncoding, pointerEncoding);
            if (frid.RecordVersion != 1)
                throw new Iso8211Exception("An inserted S-57 feature record must have RVER=1.");
            return new S57FeatureUpdate(recordIdentity, frid, feature,
                Array.Empty<S57AttributeUpdate>(), null,
                Array.Empty<S57FeatureSpatialPointer>());
        }

        if (frid.UpdateInstruction == S57RecordUpdateInstruction.Delete)
        {
            if (raw.Fields.Any(field => field.Tag is not ("0001" or "FRID")))
                throw new Iso8211Exception("An S-57 feature delete update must contain only 0001 and FRID.");
            return new S57FeatureUpdate(recordIdentity, frid, null,
                Array.Empty<S57AttributeUpdate>(), null,
                Array.Empty<S57FeatureSpatialPointer>());
        }

        foreach (var field in raw.Fields)
            if (!ModifyFields.Contains(field.Tag))
                throw new NotSupportedException($"S-57 feature modify field '{field.Tag}' is not supported by this update transaction.");

        if (raw.FindFields("FOID").Count != 0)
            throw new Iso8211Exception("S-57 feature modify updates must not replace the target FOID.");

        var attributes = new List<S57AttributeUpdate>();
        attributes.AddRange(raw.FindFields("ATTF").Select(field =>
            S57AttributeUpdateReader.Read(field, S57AttributeSet.Feature,
                attributeEncoding, lexicalLevel)));
        attributes.AddRange(raw.FindFields("NATF").Select(field =>
            S57AttributeUpdateReader.Read(field, S57AttributeSet.National,
                attributeEncoding, lexicalLevel)));
        if (attributes.Select(item => (item.Attribute.Set, item.Attribute.Code)).Distinct().Count() != attributes.Count)
            throw new Iso8211Exception("An S-57 feature modify update contains duplicate attribute codes.");

        var controlFields = raw.FindFields("FSPC");
        if (controlFields.Count > 1)
            throw new Iso8211Exception("S-57 FSPC must not repeat within one feature update.");
        S57IndexedUpdateControl? control = null;
        if (controlFields.Count == 1)
        {
            control = pointerEncoding == S57PointerEncoding.Binary
                ? S57UpdateControlReader.ReadBinary(controlFields[0])
                : S57UpdateControlReader.ReadAscii(controlFields[0],
                    ddr.FindField("FSPC") ??
                    throw new Iso8211Exception("ASCII FSPC has no DDR field definition."));
        }

        var pointers = raw.FindFields("FSPT")
            .Select(field => S57FeatureSpatialPointerReader.Read(field, pointerEncoding))
            .ToArray();
        if (control is null && pointers.Length != 0)
            throw new Iso8211Exception("S-57 FSPT changes require an FSPC pointer control field.");
        if (control is { Instruction: S57RecordUpdateInstruction.Delete } && pointers.Length != 0)
            throw new Iso8211Exception("S-57 FSPC delete updates must not carry replacement FSPT pointers.");
        if (control is { Instruction: S57RecordUpdateInstruction.Insert or S57RecordUpdateInstruction.Modify } &&
            pointers.Length != control.Count)
            throw new Iso8211Exception("S-57 FSPC count must match the number of FSPT pointers in the update record.");

        var featureControlFields = raw.FindFields("FFPC");
        if (featureControlFields.Count > 1)
            throw new Iso8211Exception("S-57 FFPC must not repeat within one feature update.");
        S57IndexedUpdateControl? featureControl = null;
        if (featureControlFields.Count == 1)
        {
            featureControl = pointerEncoding == S57PointerEncoding.Binary
                ? S57UpdateControlReader.ReadBinary(featureControlFields[0])
                : S57UpdateControlReader.ReadAscii(featureControlFields[0],
                    ddr.FindField("FFPC") ??
                    throw new Iso8211Exception("ASCII FFPC has no DDR field definition."));
        }
        var featurePointers = raw.FindFields("FFPT")
            .Select(field => S57FeatureFeaturePointerReader.Read(field, pointerEncoding))
            .ToArray();
        if (featureControl is null && featurePointers.Length != 0)
            throw new Iso8211Exception("S-57 FFPT changes require an FFPC control field.");
        if (featureControl is { Instruction: S57RecordUpdateInstruction.Delete } &&
            featurePointers.Length != 0)
            throw new Iso8211Exception("S-57 FFPC delete updates must not carry replacement FFPT pointers.");
        if (featureControl is { Instruction: S57RecordUpdateInstruction.Insert or S57RecordUpdateInstruction.Modify } &&
            featurePointers.Length != featureControl.Count)
            throw new Iso8211Exception("S-57 FFPC count must match the number of FFPT pointers in the update record.");

        return new S57FeatureUpdate(recordIdentity, frid, null,
            attributes, control, pointers)
        {
            FeaturePointerControl = featureControl,
            FeaturePointerUpdates = featurePointers
        };
    }
}

/// <summary>
/// Applies feature-record update operations to a copied feature collection.
/// The input collection is never mutated; any version, index, identity or
/// reference failure aborts the entire transaction.
/// </summary>
public static class S57FeatureUpdateTransaction
{
    public static IReadOnlyList<S57FeatureObject> Apply(
        IEnumerable<S57FeatureObject> baseFeatures,
        IEnumerable<S57FeatureUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(baseFeatures);
        ArgumentNullException.ThrowIfNull(updates);

        var records = new Dictionary<long, S57FeatureObject>();
        foreach (var feature in baseFeatures)
        {
            ArgumentNullException.ThrowIfNull(feature);
            if (!records.TryAdd(feature.RecordIdentifier.RecordId, feature))
                throw new Iso8211Exception($"Duplicate base FE record ID {feature.RecordIdentifier.RecordId}.");
        }
        ValidateGlobalFeatureIds(records.Values);

        foreach (var update in updates)
        {
            ArgumentNullException.ThrowIfNull(update);
            var frid = update.FeatureRecordIdentifier;
            if (update.RecordIdentifier.RecordName != "FE" ||
                frid.RecordName != "FE" ||
                update.RecordIdentifier.RecordId != frid.RecordId ||
                frid.RecordId < 1)
                throw new Iso8211Exception("S-57 feature update identity is inconsistent.");

            switch (frid.UpdateInstruction)
            {
                case S57RecordUpdateInstruction.Insert:
                    if (frid.RecordVersion != 1 || update.InsertedFeature is null ||
                        update.InsertedFeature.RecordIdentifier.RecordName != "FE" ||
                        update.InsertedFeature.RecordIdentifier.RecordId != frid.RecordId ||
                        update.InsertedFeature.FeatureRecordIdentifier != frid ||
                        update.AttributeUpdates.Count != 0 ||
                        update.SpatialPointerControl is not null ||
                        update.SpatialPointerUpdates.Count != 0 ||
                        update.FeaturePointerControl is not null ||
                        update.FeaturePointerUpdates.Count != 0 ||
                        records.ContainsKey(frid.RecordId))
                        throw new Iso8211Exception("S-57 feature insert requires a new FE record with RVER=1.");
                    records.Add(frid.RecordId, update.InsertedFeature);
                    ValidateGlobalFeatureIds(records.Values);
                    break;

                case S57RecordUpdateInstruction.Delete:
                    if (update.InsertedFeature is not null ||
                        update.AttributeUpdates.Count != 0 ||
                        update.SpatialPointerControl is not null ||
                        update.SpatialPointerUpdates.Count != 0 ||
                        update.FeaturePointerControl is not null ||
                        update.FeaturePointerUpdates.Count != 0 ||
                        !records.TryGetValue(frid.RecordId, out var deleteTarget))
                        throw new Iso8211Exception("S-57 feature delete does not identify an existing target record.");
                    RequireNextVersion(deleteTarget, frid);
                    records.Remove(frid.RecordId);
                    break;

                case S57RecordUpdateInstruction.Modify:
                    if (update.InsertedFeature is not null ||
                        !records.TryGetValue(frid.RecordId, out var target))
                        throw new Iso8211Exception("S-57 feature modify does not identify an existing target record.");
                    RequireNextVersion(target, frid);
                    if (target.Primitive != frid.Primitive ||
                        target.ObjectClassCode != frid.ObjectClassCode ||
                        target.FeatureRecordIdentifier.Group != frid.Group)
                        throw new Iso8211Exception("S-57 feature modify cannot change the target primitive, object class or group.");

                    var attributes = ApplyAttributes(target, update.AttributeUpdates);
                    var pointers = ApplyPointers(target.SpatialPointers,
                        update.SpatialPointerControl, update.SpatialPointerUpdates);
                    var featurePointers = ApplyFeaturePointers(target.FeaturePointers,
                        update.FeaturePointerControl, update.FeaturePointerUpdates);
                    records[frid.RecordId] = target with
                    {
                        FeatureRecordIdentifier = target.FeatureRecordIdentifier with
                        {
                            RecordVersion = frid.RecordVersion,
                            UpdateInstruction = S57RecordUpdateInstruction.Insert
                        },
                        Attributes = attributes.Feature,
                        NationalAttributes = attributes.National,
                        SpatialPointers = pointers,
                        FeaturePointers = featurePointers
                    };
                    S57FeatureRelationshipValidator.Validate(records[frid.RecordId]);
                    break;

                default:
                    throw new Iso8211Exception("Unsupported S-57 feature update instruction.");
            }
        }

        ValidateGlobalFeatureIds(records.Values);
        return records.Values.ToArray();
    }

    private static void RequireNextVersion(
        S57FeatureObject target, S57FeatureRecordIdentifier update)
    {
        if (target.FeatureRecordIdentifier.RecordVersion >= 999 ||
            update.RecordVersion != target.FeatureRecordIdentifier.RecordVersion + 1)
            throw new Iso8211Exception("S-57 feature update RVER must be exactly one higher than the target record version.");
    }

    private static (IReadOnlyList<S57FeatureAttribute> Feature,
        IReadOnlyList<S57FeatureAttribute> National) ApplyAttributes(
        S57FeatureObject target, IReadOnlyList<S57AttributeUpdate> updates)
    {
        var feature = target.Attributes.ToList();
        var national = target.NationalAttributes.ToList();
        var seen = new HashSet<(S57AttributeSet Set, int Code)>();
        foreach (var update in updates)
        {
            if (!Enum.IsDefined(update.Attribute.Set) ||
                update.Attribute.Code is < 1 or > 65535)
                throw new Iso8211Exception("S-57 feature update contains an invalid attribute identity.");
            if (!seen.Add((update.Attribute.Set, update.Attribute.Code)))
                throw new Iso8211Exception("S-57 feature update contains duplicate attribute operations.");
            var values = update.Attribute.Set == S57AttributeSet.Feature ? feature : national;
            var index = values.FindIndex(item => item.Code == update.Attribute.Code);
            if (update.Delete)
            {
                if (index >= 0)
                    values.RemoveAt(index);
            }
            else if (index >= 0)
            {
                values[index] = update.Attribute;
            }
            else
            {
                values.Add(update.Attribute);
            }
        }
        return (feature.ToArray(), national.ToArray());
    }

    private static IReadOnlyList<S57FeatureSpatialPointer> ApplyPointers(
        IReadOnlyList<S57FeatureSpatialPointer> target,
        S57IndexedUpdateControl? control,
        IReadOnlyList<S57FeatureSpatialPointer> updates)
    {
        if (control is null)
        {
            if (updates.Count != 0)
                throw new Iso8211Exception("S-57 FSPT updates require an FSPC control.");
            return target;
        }

        if (control.Index == 0 || control.Count == 0 ||
            (ulong)control.Index + control.Count - 1 > uint.MaxValue)
            throw new Iso8211Exception("S-57 FSPC index/count range is invalid.");
        if (control.Index > int.MaxValue || control.Count > int.MaxValue ||
            control.Count > 1_000_000)
            throw new Iso8211Exception("S-57 FSPC index/count exceeds the supported in-memory collection range.");
        var result = target.ToList();
        var index = (int)control.Index - 1;
        var count = (int)control.Count;
        switch (control.Instruction)
        {
            case S57RecordUpdateInstruction.Insert:
                if (index > result.Count || updates.Count != count)
                    throw new Iso8211Exception("S-57 FSPC insert index/count is outside the target pointer list.");
                result.InsertRange(index, updates);
                break;
            case S57RecordUpdateInstruction.Delete:
                if (index > result.Count - count || updates.Count != 0)
                    throw new Iso8211Exception("S-57 FSPC delete index/count is outside the target pointer list.");
                result.RemoveRange(index, count);
                break;
            case S57RecordUpdateInstruction.Modify:
                if (index > result.Count - count || updates.Count != count)
                    throw new Iso8211Exception("S-57 FSPC modify index/count is outside the target pointer list.");
                for (var offset = 0; offset < count; offset++)
                    result[index + offset] = updates[offset];
                break;
            default:
                throw new Iso8211Exception("Unsupported S-57 FSPC update instruction.");
        }
        return result.ToArray();
    }

    private static IReadOnlyList<S57FeatureFeaturePointer> ApplyFeaturePointers(
        IReadOnlyList<S57FeatureFeaturePointer> target,
        S57IndexedUpdateControl? control,
        IReadOnlyList<S57FeatureFeaturePointer> updates)
    {
        if (control is null)
        {
            if (updates.Count != 0)
                throw new Iso8211Exception("S-57 FFPT updates require an FFPC control.");
            return target;
        }
        if (control.Index == 0 || control.Count == 0 ||
            (ulong)control.Index + control.Count - 1 > uint.MaxValue ||
            control.Index > int.MaxValue || control.Count > int.MaxValue ||
            control.Count > 1_000_000)
            throw new Iso8211Exception("S-57 FFPC index/count is invalid or exceeds supported limits.");

        var result = target.ToList();
        var index = (int)control.Index - 1;
        var count = (int)control.Count;
        switch (control.Instruction)
        {
            case S57RecordUpdateInstruction.Insert:
                if (index > result.Count || updates.Count != count)
                    throw new Iso8211Exception("S-57 FFPC insert index/count is outside the target feature-pointer list.");
                result.InsertRange(index, updates);
                break;
            case S57RecordUpdateInstruction.Delete:
                if (index > result.Count - count || updates.Count != 0)
                    throw new Iso8211Exception("S-57 FFPC delete index/count is outside the target feature-pointer list.");
                result.RemoveRange(index, count);
                break;
            case S57RecordUpdateInstruction.Modify:
                if (index > result.Count - count || updates.Count != count)
                    throw new Iso8211Exception("S-57 FFPC modify index/count is outside the target feature-pointer list.");
                for (var offset = 0; offset < count; offset++)
                    result[index + offset] = updates[offset];
                break;
            default:
                throw new Iso8211Exception("S-57 FFPC has an unsupported update instruction.");
        }
        return result.ToArray();
    }

    private static void ValidateGlobalFeatureIds(IEnumerable<S57FeatureObject> features)
    {
        var identifiers = new HashSet<(string Agency, long FeatureId, int Subdivision)>();
        foreach (var feature in features)
        {
            var id = feature.FeatureIdentifier;
            if (!identifiers.Add((id.AgencyCode, id.FeatureId, id.SubdivisionCode)))
                throw new Iso8211Exception("S-57 update transaction would create duplicate global FOID identities.");
        }
    }
}
