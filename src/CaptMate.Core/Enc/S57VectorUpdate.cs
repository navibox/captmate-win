using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public sealed record S57VectorUpdate(
    S57VectorRecordIdentifier Identifier,
    S57VectorRecord? InsertedRecord,
    IReadOnlyList<S57AttributeUpdate> AttributeUpdates,
    S57IndexedUpdateControl? PointerControl,
    IReadOnlyList<S57VectorPointer> PointerUpdates,
    S57IndexedUpdateControl? CoordinateControl,
    IReadOnlyList<S57Coordinate2D> CoordinateUpdates2D,
    IReadOnlyList<S57Coordinate3D> CoordinateUpdates3D,
    IReadOnlyList<S57RealCoordinate2D> RealCoordinateUpdates2D,
    IReadOnlyList<S57RealCoordinate3D> RealCoordinateUpdates3D,
    IReadOnlyList<S57CurveCoordinateUpdate>? CurveCoordinateUpdates = null);

public sealed record S57CurveCoordinateUpdate(
    string FieldTag, IReadOnlyList<S57Coordinate2D> Coordinates);

/// <summary>
/// Parses S-57 vector-record updates for ATTV, VRPT, SG2D, SG3D, AR2D and
/// EL2D. CT2D spline-control updates and ASCII curve-coordinate updates are
/// explicitly rejected rather than interpreted as ordinary coordinates.
/// </summary>
public static class S57VectorUpdateReader
{
    private static readonly HashSet<string> InsertFields =
        new(StringComparer.Ordinal)
        {
            "0001", "VRID", "ATTV", "VRPT", "SG2D", "SG3D",
            "ARCC", "AR2D", "EL2D", "CT2D"
        };

    private static readonly HashSet<string> ModifyFields =
        new(StringComparer.Ordinal)
        {
            "0001", "VRID", "ATTV", "VRPC", "VRPT", "SGCC", "SG2D", "SG3D", "AR2D", "EL2D"
        };

    public static S57VectorUpdate Read(
        S57DataRecord raw,
        S57DataDescriptiveRecord ddr,
        S57PointerEncoding pointerEncoding = S57PointerEncoding.Binary,
        S57AttributeEncoding attributeEncoding = S57AttributeEncoding.Binary,
        S57LexicalLevel lexicalLevel = S57LexicalLevel.Level0)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(ddr);
        if (!Enum.IsDefined(pointerEncoding))
            throw new ArgumentOutOfRangeException(nameof(pointerEncoding));
        if (!Enum.IsDefined(attributeEncoding))
            throw new ArgumentOutOfRangeException(nameof(attributeEncoding));
        if (!Enum.IsDefined(lexicalLevel))
            throw new ArgumentOutOfRangeException(nameof(lexicalLevel));
        if ((pointerEncoding == S57PointerEncoding.Binary) !=
            (attributeEncoding == S57AttributeEncoding.Binary))
            throw new ArgumentException("S-57 vector update fields must use a consistent binary or ASCII encoding.");
        // ATTV update values may contain lexical-level delete markers, which
        // are valid update instructions but not ordinary base-record values.
        var identityAndGeometryRecord = new S57DataRecord(
            raw.Fields.Where(field => field.Tag is not ("ATTV" or "VRPC" or "SGCC" or "AR2D" or "EL2D" or "CT2D")).ToArray());
        var vector = pointerEncoding == S57PointerEncoding.Binary
            ? S57VectorRecordReader.Read(identityAndGeometryRecord, pointerEncoding)
            : S57VectorRecordReader.Read(identityAndGeometryRecord, ddr);
        var recordIdentity = ReadRecordIdentity(raw.RecordIdentifier, pointerEncoding);
        if (recordIdentity.Name != vector.Identifier.RecordNameCode ||
            recordIdentity.Id != vector.Identifier.RecordId)
            throw new Iso8211Exception("S-57 vector update 0001 identity does not match VRID.");

        if (vector.Identifier.UpdateInstruction == S57RecordUpdateInstruction.Insert)
        {
            foreach (var field in raw.Fields)
                if (!InsertFields.Contains(field.Tag))
                    throw new NotSupportedException($"S-57 vector insert field '{field.Tag}' is not supported.");
            if (vector.Identifier.RecordVersion != 1 ||
                raw.Fields.Any(field => field.Tag is "VRPC" or "SGCC"))
                throw new Iso8211Exception("An inserted S-57 vector record must have RVER=1 and no update-control fields.");
            var insertedVector = pointerEncoding == S57PointerEncoding.Binary
                ? S57VectorRecordReader.Read(raw, pointerEncoding)
                : S57VectorRecordReader.Read(raw, ddr);
            return new S57VectorUpdate(vector.Identifier, insertedVector,
                Array.Empty<S57AttributeUpdate>(), null,
                Array.Empty<S57VectorPointer>(), null,
                Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>(),
                Array.Empty<S57RealCoordinate2D>(), Array.Empty<S57RealCoordinate3D>());
        }

        if (vector.Identifier.UpdateInstruction == S57RecordUpdateInstruction.Delete)
        {
            if (raw.Fields.Any(field => field.Tag is not ("0001" or "VRID")))
                throw new Iso8211Exception("An S-57 vector delete update must contain only 0001 and VRID.");
            return Empty(vector.Identifier);
        }

        foreach (var field in raw.Fields)
        {
            if (!ModifyFields.Contains(field.Tag))
                throw new NotSupportedException($"S-57 vector modify field '{field.Tag}' is not supported.");
            if (field.Tag is "ARCC" or "CT2D")
                throw new NotSupportedException($"S-57 vector update field '{field.Tag}' is not supported by the coordinate update profile.");
        }

        var attributes = raw.FindFields("ATTV")
            .Select(field => S57VectorAttributeReader.ReadUpdate(
                field, attributeEncoding, lexicalLevel)).ToArray();
        if (attributes.Select(item => item.Attribute.Code).Distinct().Count() != attributes.Length)
            throw new Iso8211Exception("S-57 vector update contains duplicate ATTV attribute codes.");

        var pointerControl = ReadOptionalControl(raw, "VRPC", pointerEncoding, ddr);
        var coordinateControl = ReadOptionalControl(raw, "SGCC", pointerEncoding, ddr);
        var pointerFields = raw.FindFields("VRPT");
        if (pointerControl is null && pointerFields.Count != 0)
            throw new Iso8211Exception("S-57 VRPT changes require a VRPC pointer control field.");
        if (pointerControl is { Instruction: S57RecordUpdateInstruction.Delete } && pointerFields.Count != 0)
            throw new Iso8211Exception("S-57 VRPC delete updates must not carry replacement VRPT pointers.");
        if (pointerControl is { Instruction: S57RecordUpdateInstruction.Insert or S57RecordUpdateInstruction.Modify } &&
            pointerFields.Count != pointerControl.Count)
            throw new Iso8211Exception("S-57 VRPC count must match the number of VRPT pointers in the update record.");

        var curveCoordinateUpdates = ReadCurveCoordinateUpdates(raw, pointerEncoding);
        var hasCoordinates = vector.Coordinates2D.Count != 0 ||
            vector.Coordinates3D.Count != 0 ||
            vector.RealCoordinates2D.Count != 0 ||
            vector.RealCoordinates3D.Count != 0 ||
            curveCoordinateUpdates.Sum(item => item.Coordinates.Count) != 0;
        if (coordinateControl is { Instruction: S57RecordUpdateInstruction.Delete } && hasCoordinates)
            throw new Iso8211Exception("S-57 SGCC delete updates must not carry replacement coordinates.");
        if (coordinateControl is { Instruction: S57RecordUpdateInstruction.Insert or S57RecordUpdateInstruction.Modify })
        {
            var coordinateCount = vector.Coordinates2D.Count + vector.Coordinates3D.Count +
                vector.RealCoordinates2D.Count + vector.RealCoordinates3D.Count +
                curveCoordinateUpdates.Sum(item => item.Coordinates.Count);
            if (coordinateCount != coordinateControl.Count)
                throw new Iso8211Exception("S-57 SGCC count must match the number of coordinate tuples in the update record.");
        }
        if (coordinateControl is null && hasCoordinates &&
            (vector.Identifier.RecordNameCode != 130 ||
             raw.FindFields("SG2D").Count == 0 && raw.FindFields("SG3D").Count == 0))
            throw new Iso8211Exception("Coordinates without SGCC are supported only when adding points to a straight edge.");

        return new S57VectorUpdate(vector.Identifier, null, attributes,
            pointerControl, vector.Pointers, coordinateControl,
            vector.Coordinates2D, vector.Coordinates3D,
            vector.RealCoordinates2D, vector.RealCoordinates3D, curveCoordinateUpdates);
    }

    private static IReadOnlyList<S57CurveCoordinateUpdate> ReadCurveCoordinateUpdates(
        S57DataRecord raw, S57PointerEncoding encoding)
    {
        var fields = raw.Fields.Where(field => field.Tag is "AR2D" or "EL2D").ToArray();
        if (fields.Length == 0) return Array.Empty<S57CurveCoordinateUpdate>();
        if (encoding != S57PointerEncoding.Binary)
            throw new NotSupportedException("ASCII S-57 AR2D/EL2D update coordinates are not supported.");
        var result = new List<S57CurveCoordinateUpdate>(fields.Length);
        foreach (var field in fields)
        {
            var groupLength = field.Tag == "AR2D" ? 24 : 40;
            var pointCount = field.Tag == "AR2D" ? 3 : 5;
            if (field.Data.Length == 0 || field.Data.Length % groupLength != 0)
                throw new Iso8211Exception($"Binary S-57 {field.Tag} update must contain complete curve coordinate groups.");
            var coordinates = new List<S57Coordinate2D>(field.Data.Length / 8);
            for (var offset = 0; offset < field.Data.Length; offset += 8)
                coordinates.Add(new S57Coordinate2D(
                    BinaryPrimitives.ReadInt32LittleEndian(field.Data.AsSpan(offset, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(field.Data.AsSpan(offset + 4, 4))));
            if (coordinates.Count % pointCount != 0)
                throw new Iso8211Exception($"Binary S-57 {field.Tag} update has an incomplete coordinate group.");
            result.Add(new S57CurveCoordinateUpdate(field.Tag, coordinates));
        }
        return result;
    }

    private static S57VectorUpdate Empty(S57VectorRecordIdentifier identifier) =>
        new(identifier, null, Array.Empty<S57AttributeUpdate>(), null,
            Array.Empty<S57VectorPointer>(), null,
            Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>(),
            Array.Empty<S57RealCoordinate2D>(), Array.Empty<S57RealCoordinate3D>());

    private static S57IndexedUpdateControl? ReadOptionalControl(
        S57DataRecord raw, string tag, S57PointerEncoding encoding, S57DataDescriptiveRecord ddr)
    {
        var fields = raw.FindFields(tag);
        if (fields.Count > 1)
            throw new Iso8211Exception($"S-57 {tag} must not repeat within one vector update.");
        if (fields.Count == 0)
            return null;
        return encoding == S57PointerEncoding.Binary
            ? S57UpdateControlReader.ReadBinary(fields[0])
            : S57UpdateControlReader.ReadAscii(fields[0],
                ddr.FindField(tag) ??
                throw new Iso8211Exception($"ASCII {tag} has no DDR field definition."));
    }

    private static (int Name, long Id) ReadRecordIdentity(
        Iso8211Field field, S57PointerEncoding encoding)
    {
        if (field.Tag != "0001")
            throw new Iso8211Exception("S-57 vector update must begin with a 0001 record identifier.");
        if (encoding == S57PointerEncoding.Binary)
        {
            if (field.Data.Length != 5)
                throw new Iso8211Exception("Binary S-57 vector update 0001 must contain five bytes.");
            var name = field.Data[0];
            var id = BinaryPrimitives.ReadUInt32LittleEndian(field.Data.AsSpan(1, 4));
            if (name is not (110 or 120 or 130 or 140) || id is 0 or uint.MaxValue)
                throw new Iso8211Exception("Binary S-57 vector update 0001 has an invalid RCNM/RCID.");
            return (name, id);
        }

        if (field.Data.Length != 12)
            throw new Iso8211Exception("ASCII S-57 vector update 0001 must contain 12 characters.");
        var nameText = Encoding.ASCII.GetString(field.Data, 0, 2);
        var nameCode = nameText switch
        {
            "VI" => 110, "VC" => 120, "VE" => 130, "VF" => 140,
            _ => throw new Iso8211Exception("ASCII S-57 vector update 0001 has an invalid RCNM.")
        };
        if (!uint.TryParse(Encoding.ASCII.GetString(field.Data, 2, 10),
            NumberStyles.None, CultureInfo.InvariantCulture, out var recordId) ||
            recordId is 0 or uint.MaxValue)
            throw new Iso8211Exception("ASCII S-57 vector update 0001 has an invalid RCID.");
        return (nameCode, recordId);
    }
}

/// <summary>
/// Applies vector insert/delete/modify operations to a copied collection.
/// Supports ATTV, VRPT, SG2D/SG3D and AR2D/EL2D coordinate updates.
/// CT2D spline-control updates and projection transformations remain unsupported.
/// </summary>
public static class S57VectorUpdateTransaction
{
    public static IReadOnlyList<S57VectorRecord> Apply(
        IEnumerable<S57VectorRecord> baseRecords,
        IEnumerable<S57VectorUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(baseRecords);
        ArgumentNullException.ThrowIfNull(updates);
        var records = new Dictionary<(int Name, long Id), S57VectorRecord>();
        foreach (var record in baseRecords)
        {
            ArgumentNullException.ThrowIfNull(record);
            var key = (record.Identifier.RecordNameCode, record.Identifier.RecordId);
            if (!records.TryAdd(key, record))
                throw new Iso8211Exception($"Duplicate base S-57 vector record {record.Identifier.RecordName}/{record.Identifier.RecordId}.");
        }

        foreach (var update in updates)
        {
            ArgumentNullException.ThrowIfNull(update);
            var identifier = update.Identifier;
            var key = (identifier.RecordNameCode, identifier.RecordId);
            switch (identifier.UpdateInstruction)
            {
                case S57RecordUpdateInstruction.Insert:
                    if (identifier.RecordVersion != 1 || update.InsertedRecord is null ||
                        update.InsertedRecord.Identifier != identifier ||
                        update.AttributeUpdates.Count != 0 || update.PointerControl is not null ||
                        update.CoordinateControl is not null || records.ContainsKey(key))
                        throw new Iso8211Exception("S-57 vector insert requires a new record with RVER=1.");
                    records.Add(key, update.InsertedRecord);
                    break;

                case S57RecordUpdateInstruction.Delete:
                    if (update.InsertedRecord is not null ||
                        update.AttributeUpdates.Count != 0 || update.PointerControl is not null ||
                        update.CoordinateControl is not null ||
                        !records.TryGetValue(key, out var deleteTarget))
                        throw new Iso8211Exception("S-57 vector delete does not identify an existing target record.");
                    RequireNextVersion(deleteTarget, identifier);
                    records.Remove(key);
                    break;

                case S57RecordUpdateInstruction.Modify:
                    if (update.InsertedRecord is not null ||
                        !records.TryGetValue(key, out var target))
                        throw new Iso8211Exception("S-57 vector modify does not identify an existing target record.");
                    RequireNextVersion(target, identifier);
                    var attributes = ApplyAttributes(target.Attributes, update.AttributeUpdates);
                    var pointers = ApplyIndexed(target.Pointers, update.PointerControl,
                        update.PointerUpdates, "VRPC");
                    var coordinates = ApplyCoordinates(target, update);
                    var arcCurves = ApplyCurveCoordinates(target, update);
                    records[key] = target with
                    {
                        Identifier = target.Identifier with
                        {
                            RecordVersion = identifier.RecordVersion,
                            UpdateInstruction = S57RecordUpdateInstruction.Insert
                        },
                        Attributes = attributes,
                        Pointers = pointers,
                        Coordinates2D = coordinates.Integer2D,
                        Coordinates3D = coordinates.Integer3D,
                        RealCoordinates2D = coordinates.Real2D,
                        RealCoordinates3D = coordinates.Real3D,
                        ArcCurves = arcCurves
                    };
                    break;

                default:
                    throw new Iso8211Exception("Unsupported S-57 vector update instruction.");
            }
        }

        foreach (var record in records.Values)
            foreach (var pointer in record.Pointers)
                if (!records.ContainsKey((pointer.Target.RecordNameCode, pointer.Target.RecordId)))
                    throw new Iso8211Exception($"S-57 vector update leaves a dangling VRPT reference to {pointer.Target.RecordName}/{pointer.Target.RecordId}.");
        return records.Values.ToArray();
    }

    private static void RequireNextVersion(
        S57VectorRecord target, S57VectorRecordIdentifier update)
    {
        if (target.Identifier.RecordVersion >= 999 ||
            update.RecordVersion != target.Identifier.RecordVersion + 1)
            throw new Iso8211Exception("S-57 vector update RVER must be exactly one higher than the target record version.");
    }

    private static IReadOnlyList<S57VectorAttribute> ApplyAttributes(
        IReadOnlyList<S57VectorAttribute> target, IReadOnlyList<S57AttributeUpdate> updates)
    {
        var result = target.ToList();
        var seen = new HashSet<int>();
        foreach (var update in updates)
        {
            if (update.Attribute.Code is < 1 or > 65535 || !seen.Add(update.Attribute.Code))
                throw new Iso8211Exception("S-57 ATTV update contains an invalid or duplicate attribute code.");
            var index = result.FindIndex(item => item.Code == update.Attribute.Code);
            if (update.Delete)
            {
                if (index >= 0)
                    result.RemoveAt(index);
            }
            else
            {
                var value = new S57VectorAttribute(update.Attribute.Code, update.Attribute.Value);
                if (index >= 0)
                    result[index] = value;
                else
                    result.Add(value);
            }
        }
        return result.ToArray();
    }

    private static IReadOnlyList<T> ApplyIndexed<T>(
        IReadOnlyList<T> target,
        S57IndexedUpdateControl? control,
        IReadOnlyList<T> updates,
        string tag)
    {
        if (control is null)
        {
            if (updates.Count != 0)
                throw new Iso8211Exception($"S-57 {tag} updates require a control field.");
            return target;
        }
        if (control.Index == 0 || control.Count == 0 ||
            (ulong)control.Index + control.Count - 1 > uint.MaxValue ||
            control.Index > int.MaxValue || control.Count > int.MaxValue ||
            control.Count > 1_000_000)
            throw new Iso8211Exception($"S-57 {tag} index/count is invalid or exceeds supported limits.");

        var result = target.ToList();
        var index = (int)control.Index - 1;
        var count = (int)control.Count;
        switch (control.Instruction)
        {
            case S57RecordUpdateInstruction.Insert:
                if (index > result.Count || updates.Count != count)
                    throw new Iso8211Exception($"S-57 {tag} insert index/count is outside the target list.");
                result.InsertRange(index, updates);
                break;
            case S57RecordUpdateInstruction.Delete:
                if (index > result.Count - count || updates.Count != 0)
                    throw new Iso8211Exception($"S-57 {tag} delete index/count is outside the target list.");
                result.RemoveRange(index, count);
                break;
            case S57RecordUpdateInstruction.Modify:
                if (index > result.Count - count || updates.Count != count)
                    throw new Iso8211Exception($"S-57 {tag} modify index/count is outside the target list.");
                for (var offset = 0; offset < count; offset++)
                    result[index + offset] = updates[offset];
                break;
            default:
                throw new Iso8211Exception($"S-57 {tag} has an unsupported update instruction.");
        }
        return result.ToArray();
    }

    private sealed record CurvePoint(int DefinitionIndex, string FieldTag, S57Coordinate2D Coordinate);

    private static IReadOnlyList<S57ArcCurveDefinition> ApplyCurveCoordinates(
        S57VectorRecord target, S57VectorUpdate update)
    {
        var updates = update.CurveCoordinateUpdates ?? Array.Empty<S57CurveCoordinateUpdate>();
        if (target.ArcCurves.Count == 0)
        {
            if (updates.Count != 0)
                throw new Iso8211Exception("S-57 AR2D/EL2D update coordinates target a vector record without curve definitions.");
            return target.ArcCurves;
        }
        if (update.CoordinateControl is null)
        {
            if (updates.Count != 0)
                throw new Iso8211Exception("S-57 AR2D/EL2D coordinate changes require SGCC.");
            return target.ArcCurves;
        }

        var points = new List<CurvePoint>();
        for (var definitionIndex = 0; definitionIndex < target.ArcCurves.Count; definitionIndex++)
        {
            var definition = target.ArcCurves[definitionIndex];
            if (definition.Type == S57ArcCurveType.ArcThreePointCentre)
            {
                foreach (var arc in definition.Arcs)
                {
                    points.Add(new CurvePoint(definitionIndex, "AR2D", arc.Start));
                    points.Add(new CurvePoint(definitionIndex, "AR2D", arc.Centre));
                    points.Add(new CurvePoint(definitionIndex, "AR2D", arc.End));
                }
            }
            else if (definition.Type == S57ArcCurveType.EllipticalArc)
            {
                foreach (var ellipse in definition.EllipticalArcs)
                {
                    points.Add(new CurvePoint(definitionIndex, "EL2D", ellipse.Start));
                    points.Add(new CurvePoint(definitionIndex, "EL2D", ellipse.Centre));
                    points.Add(new CurvePoint(definitionIndex, "EL2D", ellipse.End));
                    points.Add(new CurvePoint(definitionIndex, "EL2D", ellipse.MajorAxisPoint));
                    points.Add(new CurvePoint(definitionIndex, "EL2D", ellipse.MinorAxisPoint));
                }
            }
            else
            {
                throw new NotSupportedException("SGCC updates to CT2D spline control points are not defined by the supported S-57 vector update profile.");
            }
        }

        var control = update.CoordinateControl;
        if (control.Index == 0 || control.Count == 0 ||
            control.Index > int.MaxValue || control.Count > int.MaxValue ||
            (ulong)control.Index + control.Count - 1 > uint.MaxValue)
            throw new Iso8211Exception("S-57 SGCC index/count is invalid or exceeds supported limits.");
        var index = (int)control.Index - 1;
        var count = (int)control.Count;
        var replacements = updates.SelectMany(item => item.Coordinates.Select(point =>
            new CurvePoint(-1, item.FieldTag, point))).ToArray();

        switch (control.Instruction)
        {
            case S57RecordUpdateInstruction.Insert:
                if (index > points.Count || replacements.Length != count || replacements.Length == 0)
                    throw new Iso8211Exception("S-57 SGCC curve insert index/count is outside the target coordinate sequence.");
                if (replacements.Select(item => item.FieldTag).Distinct(StringComparer.Ordinal).Count() != 1)
                    throw new NotSupportedException("A single SGCC insertion cannot span both AR2D and EL2D coordinate fields.");
                var insertTag = replacements[0].FieldTag;
                var definitionAtIndex = index < points.Count ? points[index].DefinitionIndex :
                    index > 0 ? points[index - 1].DefinitionIndex : -1;
                if (definitionAtIndex < 0 || target.ArcCurves[definitionAtIndex].Type !=
                    (insertTag == "AR2D" ? S57ArcCurveType.ArcThreePointCentre : S57ArcCurveType.EllipticalArc))
                    throw new Iso8211Exception("S-57 SGCC curve insertion must target an existing curve definition of the same field type.");
                if (index < points.Count && points[index].FieldTag != insertTag ||
                    index > 0 && points[index - 1].FieldTag != insertTag)
                    throw new Iso8211Exception("S-57 SGCC curve insertion cannot cross an AR2D/EL2D definition boundary.");
                points.InsertRange(index, replacements.Select(item => item with { DefinitionIndex = definitionAtIndex }));
                break;
            case S57RecordUpdateInstruction.Delete:
                if (index > points.Count - count || count == 0)
                    throw new Iso8211Exception("S-57 SGCC curve delete index/count is outside the target coordinate sequence.");
                points.RemoveRange(index, count);
                break;
            case S57RecordUpdateInstruction.Modify:
                if (index > points.Count - count || replacements.Length != count)
                    throw new Iso8211Exception("S-57 SGCC curve modify index/count is outside the target coordinate sequence.");
                for (var offset = 0; offset < count; offset++)
                {
                    if (points[index + offset].FieldTag != replacements[offset].FieldTag)
                        throw new Iso8211Exception("S-57 SGCC curve update field type does not match the addressed target coordinate.");
                    points[index + offset] = points[index + offset] with { Coordinate = replacements[offset].Coordinate };
                }
                break;
            default:
                throw new Iso8211Exception("Unsupported S-57 SGCC curve update instruction.");
        }

        var result = new List<S57ArcCurveDefinition>();
        for (var definitionIndex = 0; definitionIndex < target.ArcCurves.Count; definitionIndex++)
        {
            var definition = target.ArcCurves[definitionIndex];
            var coordinates = points.Where(point => point.DefinitionIndex == definitionIndex).ToArray();
            if (coordinates.Length == 0) continue;
            var expectedTag = definition.Type == S57ArcCurveType.ArcThreePointCentre ? "AR2D" : "EL2D";
            var groupSize = expectedTag == "AR2D" ? 3 : 5;
            if (coordinates.Any(point => point.FieldTag != expectedTag) || coordinates.Length % groupSize != 0)
                throw new Iso8211Exception("S-57 SGCC curve update leaves an incomplete AR2D/EL2D coordinate group.");
            if (expectedTag == "AR2D")
            {
                var arcs = new List<S57Arc>();
                for (var offset = 0; offset < coordinates.Length; offset += 3)
                    arcs.Add(new S57Arc(coordinates[offset].Coordinate, coordinates[offset + 1].Coordinate, coordinates[offset + 2].Coordinate));
                result.Add(definition with { Arcs = arcs, EllipticalArcs = Array.Empty<S57EllipticalArc>(), ControlPoints = Array.Empty<S57Coordinate2D>() });
            }
            else
            {
                var ellipses = new List<S57EllipticalArc>();
                for (var offset = 0; offset < coordinates.Length; offset += 5)
                    ellipses.Add(new S57EllipticalArc(coordinates[offset].Coordinate, coordinates[offset + 1].Coordinate,
                        coordinates[offset + 2].Coordinate, coordinates[offset + 3].Coordinate, coordinates[offset + 4].Coordinate));
                result.Add(definition with { Arcs = Array.Empty<S57Arc>(), EllipticalArcs = ellipses, ControlPoints = Array.Empty<S57Coordinate2D>() });
            }
        }
        return result;
    }

    private static (IReadOnlyList<S57Coordinate2D> Integer2D,
        IReadOnlyList<S57Coordinate3D> Integer3D,
        IReadOnlyList<S57RealCoordinate2D> Real2D,
        IReadOnlyList<S57RealCoordinate3D> Real3D) ApplyCoordinates(
        S57VectorRecord target, S57VectorUpdate update)
    {
        var hasUpdateCoordinates = update.CoordinateUpdates2D.Count != 0 ||
            update.CoordinateUpdates3D.Count != 0 ||
            update.RealCoordinateUpdates2D.Count != 0 ||
            update.RealCoordinateUpdates3D.Count != 0;
        if (update.CoordinateControl is null)
        {
            if (!hasUpdateCoordinates)
                return (target.Coordinates2D, target.Coordinates3D,
                    target.RealCoordinates2D, target.RealCoordinates3D);
            if (target.Identifier.RecordNameCode != 130 || target.ArcCurves.Count != 0 ||
                target.Pointers.Count != 2 ||
                target.Pointers[0].Topology != S57TopologyIndicator.BeginningNode ||
                target.Pointers[1].Topology != S57TopologyIndicator.EndNode ||
                target.Coordinates2D.Count + target.Coordinates3D.Count +
                target.RealCoordinates2D.Count + target.RealCoordinates3D.Count != 0)
                throw new Iso8211Exception("S-57 coordinate insertion without SGCC is valid only for a straight edge with no existing coordinate tuples.");
            if (update.CoordinateUpdates2D.Count != 0)
                return (update.CoordinateUpdates2D, target.Coordinates3D,
                    target.RealCoordinates2D, target.RealCoordinates3D);
            if (update.CoordinateUpdates3D.Count != 0)
                return (target.Coordinates2D, update.CoordinateUpdates3D,
                    target.RealCoordinates2D, target.RealCoordinates3D);
            if (update.RealCoordinateUpdates2D.Count != 0)
                return (target.Coordinates2D, target.Coordinates3D,
                    update.RealCoordinateUpdates2D, target.RealCoordinates3D);
            return (target.Coordinates2D, target.Coordinates3D,
                target.RealCoordinates2D, update.RealCoordinateUpdates3D);
        }

        if (target.ArcCurves.Count != 0)
        {
            if (hasUpdateCoordinates)
                throw new Iso8211Exception("S-57 SGCC update cannot mix curve coordinates with SG2D/SG3D coordinates.");
            return (target.Coordinates2D, target.Coordinates3D,
                target.RealCoordinates2D, target.RealCoordinates3D);
        }
        var control = update.CoordinateControl;
        var hasInteger2D = target.Coordinates2D.Count != 0 || update.CoordinateUpdates2D.Count != 0;
        var hasInteger3D = target.Coordinates3D.Count != 0 || update.CoordinateUpdates3D.Count != 0;
        var hasReal2D = target.RealCoordinates2D.Count != 0 || update.RealCoordinateUpdates2D.Count != 0;
        var hasReal3D = target.RealCoordinates3D.Count != 0 || update.RealCoordinateUpdates3D.Count != 0;
        var dimensions = (hasInteger2D ? 1 : 0) + (hasInteger3D ? 1 : 0) +
            (hasReal2D ? 1 : 0) + (hasReal3D ? 1 : 0);
        if (dimensions > 1)
            throw new Iso8211Exception("S-57 SGCC update must use the same single coordinate representation as its target record.");

        if (hasInteger2D)
            return (ApplyIndexed(target.Coordinates2D, control, update.CoordinateUpdates2D, "SGCC"),
                target.Coordinates3D, target.RealCoordinates2D, target.RealCoordinates3D);
        if (hasInteger3D)
            return (target.Coordinates2D,
                ApplyIndexed(target.Coordinates3D, control, update.CoordinateUpdates3D, "SGCC"),
                target.RealCoordinates2D, target.RealCoordinates3D);
        if (hasReal2D)
            return (target.Coordinates2D, target.Coordinates3D,
                ApplyIndexed(target.RealCoordinates2D, control, update.RealCoordinateUpdates2D, "SGCC"),
                target.RealCoordinates3D);
        if (hasReal3D)
            return (target.Coordinates2D, target.Coordinates3D, target.RealCoordinates2D,
                ApplyIndexed(target.RealCoordinates3D, control, update.RealCoordinateUpdates3D, "SGCC"));
        if (control.Instruction == S57RecordUpdateInstruction.Delete)
            throw new Iso8211Exception("S-57 SGCC cannot delete coordinates from a target with no coordinate tuples.");
        throw new Iso8211Exception("S-57 SGCC update has no supported coordinate tuples.");
    }
}
