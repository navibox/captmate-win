using CaptMate.Core.Geo;

namespace CaptMate.Core.Enc;

public enum S57FeatureGeometryKind
{
    None,
    Point,
    LineString
}

public sealed record S57FeatureGeometry(
    S57FeatureGeometryKind Kind,
    IReadOnlyList<GeoPosition> Coordinates,
    IReadOnlyList<decimal> ScaledThirdCoordinates);

/// <summary>
/// Immutable lookup of decoded vector records by their S-57 spatial record key.
/// Duplicate record identities are rejected instead of silently overwriting data.
/// </summary>
public sealed class S57VectorRecordStore
{
    private readonly IReadOnlyDictionary<(int RecordNameCode, long RecordId), S57VectorRecord> _records;

    public S57VectorRecordStore(IEnumerable<S57VectorRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var index = new Dictionary<(int RecordNameCode, long RecordId), S57VectorRecord>();
        foreach (var record in records)
        {
            ArgumentNullException.ThrowIfNull(record);
            var key = (record.Identifier.RecordNameCode, record.Identifier.RecordId);
            if (!index.TryAdd(key, record))
                throw new Iso8211Exception($"Duplicate S-57 spatial record {record.Identifier.RecordName}/{record.Identifier.RecordId}.");
        }
        _records = index;
    }

    public S57VectorRecord Get(S57SpatialRecordReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!_records.TryGetValue((reference.RecordNameCode, reference.RecordId), out var record))
            throw new Iso8211Exception($"S-57 spatial record {reference.RecordName}/{reference.RecordId} was not found.");
        return record;
    }
}

/// <summary>
/// Reconstructs point and line feature geometry from FSPT references and
/// vector records. Area/face topology, curved geometry and non-geographic
/// coordinate systems are explicitly unsupported in this first reconstruction slice.
/// </summary>
public static class S57FeatureGeometryBuilder
{
    public static S57FeatureGeometry Build(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57CoordinateMultipliers multipliers)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(spatialRecords);
        ArgumentNullException.ThrowIfNull(multipliers);
        if (multipliers.Units != S57CoordinateUnits.Geographic)
            throw new NotSupportedException("Geometry reconstruction currently requires geographic DSPM coordinate units.");

        return feature.Primitive switch
        {
            S57FeaturePrimitive.NoGeometry => BuildNoGeometry(feature),
            S57FeaturePrimitive.Point => BuildPoint(feature, spatialRecords, multipliers),
            S57FeaturePrimitive.Line => BuildLine(feature, spatialRecords, multipliers),
            S57FeaturePrimitive.Area => throw new NotSupportedException(
                "Area geometry requires face/edge ring reconstruction and is not yet implemented."),
            _ => throw new Iso8211Exception("Unsupported S-57 feature geometric primitive.")
        };
    }

    private static S57FeatureGeometry BuildNoGeometry(S57FeatureObject feature)
    {
        if (feature.SpatialPointers.Count != 0)
            throw new Iso8211Exception("An S-57 feature with PRIM=N cannot have spatial pointers.");
        return new S57FeatureGeometry(S57FeatureGeometryKind.None, Array.Empty<GeoPosition>(), Array.Empty<decimal>());
    }

    private static S57FeatureGeometry BuildPoint(
        S57FeatureObject feature, S57VectorRecordStore store, S57CoordinateMultipliers multipliers)
    {
        if (feature.SpatialPointers.Count != 1)
            throw new Iso8211Exception("An S-57 point feature must reference exactly one spatial record.");
        var target = feature.SpatialPointers[0].Target;
        if (target.RecordNameCode is not (110 or 120))
            throw new Iso8211Exception("An S-57 point feature must reference an isolated or connected node.");
        var node = store.Get(target);
        if (node.Coordinates2D.Count == 1 && node.Coordinates3D.Count == 0)
            return new S57FeatureGeometry(S57FeatureGeometryKind.Point,
                [node.Coordinates2D[0].ToGeographicPosition(multipliers)], Array.Empty<decimal>());
        if (node.Coordinates3D.Count == 1 && node.Coordinates2D.Count == 0)
        {
            var scaled = node.Coordinates3D[0].Scale(multipliers);
            return new S57FeatureGeometry(S57FeatureGeometryKind.Point,
                [new GeoPosition(scaled.Y, scaled.X)], [scaled.ThirdCoordinate]);
        }
        throw new Iso8211Exception("A point feature node must contain exactly one SG2D or SG3D coordinate.");
    }

    private static S57FeatureGeometry BuildLine(
        S57FeatureObject feature, S57VectorRecordStore store, S57CoordinateMultipliers multipliers)
    {
        if (feature.SpatialPointers.Count == 0)
            throw new Iso8211Exception("An S-57 line feature must reference at least one edge.");
        var coordinates = new List<GeoPosition>();
        foreach (var featurePointer in feature.SpatialPointers)
        {
            if (featurePointer.Target.RecordNameCode != 130)
                throw new Iso8211Exception("An S-57 line feature must reference edge records.");
            if (featurePointer.Orientation == S57PointerOrientation.Null)
                throw new Iso8211Exception("A line feature edge pointer must specify forward or reverse orientation.");

            var edge = store.Get(featurePointer.Target);
            if (edge.Identifier.RecordNameCode != 130 || edge.Coordinates3D.Count != 0)
                throw new Iso8211Exception("A line feature edge must be a 2-D edge vector record.");
            var beginnings = edge.Pointers.Where(pointer =>
                pointer.Topology == S57TopologyIndicator.BeginningNode).ToArray();
            var endings = edge.Pointers.Where(pointer =>
                pointer.Topology == S57TopologyIndicator.EndNode).ToArray();
            if (beginnings.Length != 1 || endings.Length != 1)
                throw new Iso8211Exception("An S-57 edge must reference exactly one beginning and one end node.");

            var startNode = store.Get(beginnings[0].Target);
            var endNode = store.Get(endings[0].Target);
            if (startNode.Identifier.RecordNameCode != 120 || endNode.Identifier.RecordNameCode != 120 ||
                startNode.Coordinates2D.Count != 1 || endNode.Coordinates2D.Count != 1)
                throw new Iso8211Exception("An S-57 edge endpoint must resolve to one connected-node SG2D coordinate.");

            var edgeCoordinates = new List<GeoPosition>
            {
                startNode.Coordinates2D[0].ToGeographicPosition(multipliers)
            };
            edgeCoordinates.AddRange(edge.Coordinates2D.Select(
                coordinate => coordinate.ToGeographicPosition(multipliers)));
            edgeCoordinates.Add(endNode.Coordinates2D[0].ToGeographicPosition(multipliers));

            if (featurePointer.Orientation == S57PointerOrientation.Reverse)
                edgeCoordinates.Reverse();

            if (coordinates.Count != 0)
            {
                if (coordinates[^1] != edgeCoordinates[0])
                    throw new Iso8211Exception("Adjacent S-57 line edges do not share a matching endpoint.");
                coordinates.AddRange(edgeCoordinates.Skip(1));
            }
            else
            {
                coordinates.AddRange(edgeCoordinates);
            }
        }

        if (coordinates.Count < 2)
            throw new Iso8211Exception("An S-57 line geometry must contain at least two coordinates.");
        return new S57FeatureGeometry(S57FeatureGeometryKind.LineString, coordinates, Array.Empty<decimal>());
    }
}
