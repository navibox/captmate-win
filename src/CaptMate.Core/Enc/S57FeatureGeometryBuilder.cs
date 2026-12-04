using CaptMate.Core.Geo;

namespace CaptMate.Core.Enc;

public enum S57FeatureGeometryKind
{
    None,
    Point,
    MultiPoint,
    LineString,
    Polygon
}

public sealed record S57GeometryRing(
    S57PointerUsage Usage,
    IReadOnlyList<GeoPosition> Coordinates);

public sealed record S57FeatureGeometry(
    S57FeatureGeometryKind Kind,
    IReadOnlyList<GeoPosition> Coordinates,
    IReadOnlyList<decimal> ScaledThirdCoordinates,
    IReadOnlyList<S57GeometryRing> Rings);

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
/// Reconstructs points, lines and edge-based area rings from FSPT references
/// and vector records. Full-topology face references, curved edges and
/// non-geographic coordinate systems are explicitly unsupported.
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
            S57FeaturePrimitive.Area => BuildArea(feature, spatialRecords, multipliers),
            _ => throw new Iso8211Exception("Unsupported S-57 feature geometric primitive.")
        };
    }

    private static S57FeatureGeometry BuildNoGeometry(S57FeatureObject feature)
    {
        if (feature.SpatialPointers.Count != 0)
            throw new Iso8211Exception("An S-57 feature with PRIM=N cannot have spatial pointers.");
        return new S57FeatureGeometry(S57FeatureGeometryKind.None,
            Array.Empty<GeoPosition>(), Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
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
                [node.Coordinates2D[0].ToGeographicPosition(multipliers)],
                Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
        if (node.Coordinates3D.Count > 0 && node.Coordinates2D.Count == 0)
        {
            var scaled = node.Coordinates3D.Select(coordinate => coordinate.Scale(multipliers)).ToArray();
            var positions = scaled.Select(coordinate => new GeoPosition(coordinate.Y, coordinate.X)).ToArray();
            return new S57FeatureGeometry(
                positions.Length == 1 ? S57FeatureGeometryKind.Point : S57FeatureGeometryKind.MultiPoint,
                positions, scaled.Select(coordinate => coordinate.ThirdCoordinate).ToArray(),
                Array.Empty<S57GeometryRing>());
        }
        throw new Iso8211Exception("A point feature node must contain one SG2D coordinate or one or more SG3D sounding coordinates.");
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
            var edgeCoordinates = BuildEdgeCoordinates(
                store.Get(featurePointer.Target), store, multipliers);
            ApplyOrientation(edgeCoordinates, featurePointer.Orientation);
            AppendConnectedPath(coordinates, edgeCoordinates, "line");
        }

        if (coordinates.Count < 2)
            throw new Iso8211Exception("An S-57 line geometry must contain at least two coordinates.");
        return new S57FeatureGeometry(S57FeatureGeometryKind.LineString,
            coordinates, Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
    }

    private static S57FeatureGeometry BuildArea(
        S57FeatureObject feature, S57VectorRecordStore store, S57CoordinateMultipliers multipliers)
    {
        if (feature.SpatialPointers.Count == 0)
            throw new Iso8211Exception("An S-57 area feature must reference at least one edge or face.");

        IReadOnlyList<S57GeometryRing> rings;
        if (feature.SpatialPointers.All(pointer => pointer.Target.RecordNameCode == 140))
        {
            var faceRings = new List<S57GeometryRing>();
            foreach (var facePointer in feature.SpatialPointers)
            {
                var face = store.Get(facePointer.Target);
                if (face.Identifier.RecordNameCode != 140 || face.Pointers.Count == 0)
                    throw new Iso8211Exception("An S-57 face record must contain edge pointers.");
                if (face.Pointers.Any(pointer => pointer.Target.RecordNameCode != 130 ||
                    pointer.Topology != S57TopologyIndicator.Null))
                    throw new Iso8211Exception("A full-topology face must reference edges with a null topology indicator.");

                var edgePointers = face.Pointers.Select(pointer => new S57FeatureSpatialPointer(
                    pointer.Target, pointer.Orientation, pointer.Usage, pointer.Masking)).ToArray();
                faceRings.AddRange(BuildEdgeRings(edgePointers, store, multipliers));
            }
            rings = faceRings;
        }
        else
        {
            if (feature.SpatialPointers.Any(pointer => pointer.Target.RecordNameCode != 130))
                throw new Iso8211Exception("An edge-based S-57 area feature must reference only edge records.");
            rings = BuildEdgeRings(feature.SpatialPointers, store, multipliers);
        }

        if (rings.Count == 0 || rings[0].Usage == S57PointerUsage.Interior)
            throw new Iso8211Exception("An S-57 area must encode an exterior boundary before interior boundaries.");

        var coordinates = rings.SelectMany(ring => ring.Coordinates).ToArray();
        return new S57FeatureGeometry(S57FeatureGeometryKind.Polygon,
            coordinates, Array.Empty<decimal>(), rings);
    }

    private static IReadOnlyList<S57GeometryRing> BuildEdgeRings(
        IReadOnlyList<S57FeatureSpatialPointer> edgePointers,
        S57VectorRecordStore store,
        S57CoordinateMultipliers multipliers)
    {
        if (edgePointers.Count == 0)
            throw new Iso8211Exception("An S-57 area boundary must contain edge pointers.");

        var rings = new List<S57GeometryRing>();
        var current = new List<GeoPosition>();
        S57PointerUsage? currentUsage = null;

        foreach (var featurePointer in edgePointers)
        {
            if (featurePointer.Target.RecordNameCode != 130)
                throw new Iso8211Exception("An S-57 area boundary must reference edge records.");
            if (featurePointer.Orientation == S57PointerOrientation.Null)
                throw new Iso8211Exception("An S-57 area edge pointer must specify forward or reverse orientation.");
            if (featurePointer.Usage is not (S57PointerUsage.Exterior or
                S57PointerUsage.Interior or S57PointerUsage.ExteriorTruncated))
                throw new Iso8211Exception("An S-57 area edge pointer must specify exterior, interior or truncated-exterior usage.");

            var edgeCoordinates = BuildEdgeCoordinates(
                store.Get(featurePointer.Target), store, multipliers);
            ApplyOrientation(edgeCoordinates, featurePointer.Orientation);

            if (current.Count == 0)
            {
                currentUsage = featurePointer.Usage;
                current.AddRange(edgeCoordinates);
                continue;
            }

            if (featurePointer.Usage != currentUsage || current[^1] == current[0])
            {
                rings.Add(FinalizeRing(currentUsage!.Value, current));
                current = new List<GeoPosition>(edgeCoordinates);
                currentUsage = featurePointer.Usage;
                continue;
            }

            AppendConnectedPath(current, edgeCoordinates, "area boundary");
        }

        if (current.Count != 0)
            rings.Add(FinalizeRing(currentUsage!.Value, current));
        return rings;
    }

    private static List<GeoPosition> BuildEdgeCoordinates(
        S57VectorRecord edge, S57VectorRecordStore store, S57CoordinateMultipliers multipliers)
    {
        if (edge.Identifier.RecordNameCode != 130 || edge.Coordinates3D.Count != 0)
            throw new Iso8211Exception("An S-57 boundary must resolve to a 2-D edge vector record.");

        if (edge.Pointers.Count == 0)
        {
            if (edge.Coordinates2D.Count < 2)
                throw new Iso8211Exception("A spaghetti edge must contain at least two SG2D coordinates.");
            return edge.Coordinates2D.Select(coordinate =>
                coordinate.ToGeographicPosition(multipliers)).ToList();
        }

        var beginnings = edge.Pointers.Where(pointer =>
            pointer.Topology == S57TopologyIndicator.BeginningNode).ToArray();
        var endings = edge.Pointers.Where(pointer =>
            pointer.Topology == S57TopologyIndicator.EndNode).ToArray();
        if (beginnings.Length != 1 || endings.Length != 1)
            throw new Iso8211Exception("An S-57 edge must reference exactly one beginning and one end node.");

        var startNode = store.Get(beginnings[0].Target);
        var endNode = store.Get(endings[0].Target);
        if (startNode.Identifier.RecordNameCode != 120 || endNode.Identifier.RecordNameCode != 120 ||
            startNode.Coordinates2D.Count != 1 || startNode.Coordinates3D.Count != 0 ||
            endNode.Coordinates2D.Count != 1 || endNode.Coordinates3D.Count != 0)
            throw new Iso8211Exception("An S-57 edge endpoint must resolve to one connected-node SG2D coordinate.");

        var coordinates = new List<GeoPosition>
        {
            startNode.Coordinates2D[0].ToGeographicPosition(multipliers)
        };
        coordinates.AddRange(edge.Coordinates2D.Select(
            coordinate => coordinate.ToGeographicPosition(multipliers)));
        coordinates.Add(endNode.Coordinates2D[0].ToGeographicPosition(multipliers));
        return coordinates;
    }

    private static void ApplyOrientation(List<GeoPosition> coordinates, S57PointerOrientation orientation)
    {
        if (orientation == S57PointerOrientation.Reverse)
            coordinates.Reverse();
        else if (orientation is not (S57PointerOrientation.Forward or S57PointerOrientation.Null))
            throw new Iso8211Exception("S-57 edge orientation must be forward, reverse or null.");
    }

    private static void AppendConnectedPath(
        List<GeoPosition> destination, IReadOnlyList<GeoPosition> path, string geometryName)
    {
        if (path.Count < 2)
            throw new Iso8211Exception($"An S-57 {geometryName} edge must contain at least two coordinates.");
        if (destination.Count != 0)
        {
            if (destination[^1] != path[0])
                throw new Iso8211Exception($"Adjacent S-57 {geometryName} edges do not share a matching endpoint.");
            destination.AddRange(path.Skip(1));
        }
        else
        {
            destination.AddRange(path);
        }
    }

    private static S57GeometryRing FinalizeRing(
        S57PointerUsage usage, IReadOnlyList<GeoPosition> coordinates)
    {
        if (coordinates.Count < 4 || coordinates[0] != coordinates[^1])
            throw new Iso8211Exception("S-57 area boundaries must be explicitly closed and contain at least three distinct vertices.");
        return new S57GeometryRing(usage, coordinates.ToArray());
    }
}
