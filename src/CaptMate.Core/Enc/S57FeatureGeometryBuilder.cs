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

    /// <summary>
    /// Converts every projected coordinate in this store to geographic
    /// coordinates using an explicitly supplied Transverse Mercator definition.
    /// Curved records are rejected until their planar curve controls are
    /// densified in projected space before inverse projection.
    /// </summary>
    public S57VectorRecordStore ToGeographic(
        S57CoordinateMultipliers multipliers,
        long compilationScale,
        S57TransverseMercatorProjection projection)
    {
        ArgumentNullException.ThrowIfNull(multipliers);
        ArgumentNullException.ThrowIfNull(projection);
        if (multipliers.Units != S57CoordinateUnits.Projected)
            throw new ArgumentException("Projected coordinate multipliers are required.", nameof(multipliers));
        if (compilationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(compilationScale));

        GeoPosition Convert(double easting, double northing)
        {
            if (!double.IsFinite(easting) || !double.IsFinite(northing))
                throw new Iso8211Exception("Projected S-57 coordinate must be finite.");
            return projection.Unproject(new S57ProjectedCoordinate(easting, northing));
        }

        decimal DecimalCoordinate(double value)
        {
            if (!double.IsFinite(value))
                throw new Iso8211Exception("Projected coordinate conversion produced a non-finite geographic value.");
            try { return checked((decimal)value); }
            catch (OverflowException exception)
            {
                throw new Iso8211Exception($"Projected coordinate cannot be represented as a decimal: {exception.Message}");
            }
        }

        var converted = new List<S57VectorRecord>(_records.Count);
        foreach (var record in _records.Values)
        {
            if ((record.Coordinates2D.Count != 0 && record.RealCoordinates2D.Count != 0) ||
                (record.Coordinates3D.Count != 0 && record.RealCoordinates3D.Count != 0) ||
                ((record.Coordinates2D.Count != 0 || record.RealCoordinates2D.Count != 0) &&
                 (record.Coordinates3D.Count != 0 || record.RealCoordinates3D.Count != 0)))
                throw new Iso8211Exception("Projected S-57 vector record contains mixed or conflicting coordinate encodings.");
            var real2D = record.Coordinates2D.Select(coordinate =>
            {
                var position = Convert(
                    coordinate.X / (double)multipliers.CoordinateMultiplier,
                    coordinate.Y / (double)multipliers.CoordinateMultiplier);
                return new S57RealCoordinate2D(
                    DecimalCoordinate(position.LatitudeDegrees),
                    DecimalCoordinate(position.LongitudeDegrees));
            }).Concat(record.RealCoordinates2D.Select(coordinate =>
            {
                var position = Convert((double)coordinate.X, (double)coordinate.Y);
                return new S57RealCoordinate2D(
                    DecimalCoordinate(position.LatitudeDegrees),
                    DecimalCoordinate(position.LongitudeDegrees));
            })).ToArray();

            if (record.ArcCurves.Count != 0)
            {
                if (real2D.Length != 0 || record.Coordinates3D.Count != 0 || record.RealCoordinates3D.Count != 0)
                    throw new Iso8211Exception("Projected S-57 curved edges cannot mix curve definitions with coordinate tuples.");
                var curvePath = new List<GeoPosition>();
                foreach (var definition in record.ArcCurves)
                {
                    if (definition.Surface != S57ConstructionSurface.Planar ||
                        definition.Type is not (S57ArcCurveType.ArcThreePointCentre or S57ArcCurveType.EllipticalArc))
                        throw new NotSupportedException(
                            "Projected curved edges currently support planar circular and elliptical arcs only.");
                    var paths = S57PlanarArcInterpolator.Interpolate(
                        definition, compilationScale, multipliers.CoordinateMultiplier,
                        projection.ProjectedUnitsPerMeter);
                    foreach (var path in paths)
                    {
                        if (path.Count < 2)
                            throw new Iso8211Exception("Projected S-57 curve segment must contain at least two points.");
                        var convertedPath = path.Select(point => Convert((double)point.X, (double)point.Y)).ToArray();
                        if (curvePath.Count != 0)
                        {
                            if (curvePath[^1] != convertedPath[0])
                                throw new Iso8211Exception("Consecutive projected S-57 curve segments do not share an endpoint.");
                            curvePath.AddRange(convertedPath.Skip(1));
                        }
                        else
                        {
                            curvePath.AddRange(convertedPath);
                        }
                    }
                }
                if (curvePath.Count < 2)
                    throw new Iso8211Exception("Projected S-57 curved edge must contain at least two interpolated points.");
                // ARCC/CT2D coordinates describe the curve itself. For a
                // topological edge, connected-node positions are joined to
                // the first and last curve coordinates by implied straight
                // segments in BuildEdgeCoordinates; they do not replace the
                // curve endpoints.
                real2D = curvePath.Select(position => new S57RealCoordinate2D(
                    DecimalCoordinate(position.LatitudeDegrees),
                    DecimalCoordinate(position.LongitudeDegrees))).ToArray();
            }

            var real3D = record.Coordinates3D.Select(coordinate =>
            {
                var position = Convert(
                    coordinate.X / (double)multipliers.CoordinateMultiplier,
                    coordinate.Y / (double)multipliers.CoordinateMultiplier);
                return new S57RealCoordinate3D(
                    DecimalCoordinate(position.LatitudeDegrees),
                    DecimalCoordinate(position.LongitudeDegrees),
                    coordinate.ThirdCoordinate / (decimal)multipliers.SoundingMultiplier);
            }).Concat(record.RealCoordinates3D.Select(coordinate =>
            {
                var position = Convert((double)coordinate.X, (double)coordinate.Y);
                return new S57RealCoordinate3D(
                    DecimalCoordinate(position.LatitudeDegrees),
                    DecimalCoordinate(position.LongitudeDegrees),
                    coordinate.ThirdCoordinate);
            })).ToArray();

            converted.Add(record with
            {
                Coordinates2D = Array.Empty<S57Coordinate2D>(),
                Coordinates3D = Array.Empty<S57Coordinate3D>(),
                RealCoordinates2D = real2D,
                RealCoordinates3D = real3D,
                ArcCurves = Array.Empty<S57ArcCurveDefinition>()
            });
        }

        return new S57VectorRecordStore(converted);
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
/// Reconstructs points, lines and area rings from edge-based and full-topology
/// face references. Curved edges require explicit geodetic context; datum
/// transformations require caller-supplied authoritative parameters. ASCII real
/// coordinates require direct DSPM multipliers.
/// </summary>
public static class S57FeatureGeometryBuilder
{
    public static S57FeatureGeometry Build(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57CoordinateMultipliers multipliers) =>
        BuildCore(feature, spatialRecords, multipliers, null, null);

    public static S57FeatureGeometry Build(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57DataSetParameters dataSetParameters,
        S57ReferenceEllipsoid referenceEllipsoid,
        bool sourceDatumIsWgs84)
    {
        ArgumentNullException.ThrowIfNull(dataSetParameters);
        ArgumentNullException.ThrowIfNull(referenceEllipsoid);
        if (!sourceDatumIsWgs84 || referenceEllipsoid != S57ReferenceEllipsoid.Wgs84)
            throw new NotSupportedException("Ellipsoidal arc geometry requires explicit confirmation that the source datum and reference ellipsoid are WGS 84.");
        return BuildCore(feature, spatialRecords,
            dataSetParameters.CoordinateMultipliers,
            dataSetParameters.CompilationScale, referenceEllipsoid);
    }

    /// <summary>
    /// Reconstructs geometry in its source geographic datum and explicitly
    /// transforms every resulting vertex to WGS 84 using caller-supplied
    /// authoritative Helmert parameters. DSPM datum codes are never guessed.
    /// </summary>
    public static S57FeatureGeometry Build(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57DataSetParameters dataSetParameters,
        S57GeodeticDatumTransform datumTransform)
    {
        ArgumentNullException.ThrowIfNull(dataSetParameters);
        ArgumentNullException.ThrowIfNull(datumTransform);
        var sourceGeometry = BuildCore(feature, spatialRecords,
            dataSetParameters.CoordinateMultipliers,
            dataSetParameters.CompilationScale,
            datumTransform.SourceEllipsoid);
        return TransformGeometry(sourceGeometry, datumTransform);
    }

    /// <summary>
    /// Reconstructs projected COUN=EN feature geometry using explicit
    /// Transverse Mercator and Helmert operations. Coordinates are first
    /// inverse-projected on the operation's source ellipsoid, then transformed
    /// to WGS 84. No CRS is inferred from DSPM numeric codes.
    /// </summary>
    public static S57FeatureGeometry Build(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57DataSetParameters dataSetParameters,
        S57TransverseMercatorProjection projection,
        S57GeodeticDatumTransform datumTransform)
    {
        ArgumentNullException.ThrowIfNull(dataSetParameters);
        ArgumentNullException.ThrowIfNull(spatialRecords);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(datumTransform);
        if (dataSetParameters.CoordinateUnits != S57CoordinateUnits.Projected)
            throw new NotSupportedException("This geometry overload requires DSPM COUN=EN projected coordinates.");
        if (projection.Ellipsoid != datumTransform.SourceEllipsoid)
            throw new ArgumentException(
                "Projection ellipsoid and Helmert source ellipsoid must match.", nameof(datumTransform));

        var geographicRecords = spatialRecords.ToGeographic(
            dataSetParameters.CoordinateMultipliers, dataSetParameters.CompilationScale, projection);
        var geographicMultipliers = new S57CoordinateMultipliers(
            1, 1, S57CoordinateUnits.Geographic);
        var sourceGeometry = BuildCore(feature, geographicRecords,
            geographicMultipliers, dataSetParameters.CompilationScale, null);
        return TransformGeometry(sourceGeometry, datumTransform);
    }

    private static S57FeatureGeometry TransformGeometry(
        S57FeatureGeometry geometry, S57GeodeticDatumTransform transform)
    {
        var coordinates = geometry.Coordinates
            .Select(transform.TransformToWgs84).ToArray();
        var rings = geometry.Rings.Select(ring => new S57GeometryRing(
            ring.Usage, ring.Coordinates.Select(transform.TransformToWgs84).ToArray())).ToArray();
        return geometry with { Coordinates = coordinates, Rings = rings };
    }

    private static S57FeatureGeometry BuildCore(
        S57FeatureObject feature,
        S57VectorRecordStore spatialRecords,
        S57CoordinateMultipliers multipliers,
        long? compilationScale,
        S57ReferenceEllipsoid? referenceEllipsoid)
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
            S57FeaturePrimitive.Line => BuildLine(feature, spatialRecords, multipliers,
                compilationScale, referenceEllipsoid),
            S57FeaturePrimitive.Area => BuildArea(feature, spatialRecords, multipliers,
                compilationScale, referenceEllipsoid),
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

        if (node.Coordinates2D.Count == 1 && node.RealCoordinates2D.Count == 0 &&
            node.Coordinates3D.Count == 0 && node.RealCoordinates3D.Count == 0)
            return new S57FeatureGeometry(S57FeatureGeometryKind.Point,
                [node.Coordinates2D[0].ToGeographicPosition(multipliers)],
                Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
        if (node.RealCoordinates2D.Count == 1 && node.Coordinates2D.Count == 0 &&
            node.Coordinates3D.Count == 0 && node.RealCoordinates3D.Count == 0)
        {
            RequireDirectAsciiMultipliers(multipliers, threeDimensional: false);
            return new S57FeatureGeometry(S57FeatureGeometryKind.Point,
                [node.RealCoordinates2D[0].ToGeographicPosition(multipliers.Units)],
                Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
        }

        if (node.Coordinates2D.Count == 0 && node.RealCoordinates2D.Count == 0 &&
            node.RealCoordinates3D.Count == 0 && node.Coordinates3D.Count > 0)
        {
            var scaled = node.Coordinates3D.Select(coordinate => coordinate.Scale(multipliers)).ToArray();
            var positions = scaled.Select(coordinate => new GeoPosition(coordinate.Y, coordinate.X)).ToArray();
            return new S57FeatureGeometry(
                positions.Length == 1 ? S57FeatureGeometryKind.Point : S57FeatureGeometryKind.MultiPoint,
                positions, scaled.Select(coordinate => coordinate.ThirdCoordinate).ToArray(),
                Array.Empty<S57GeometryRing>());
        }
        if (node.Coordinates2D.Count == 0 && node.RealCoordinates2D.Count == 0 &&
            node.Coordinates3D.Count == 0 && node.RealCoordinates3D.Count > 0)
        {
            RequireDirectAsciiMultipliers(multipliers, threeDimensional: true);
            var scaled = node.RealCoordinates3D
                .Select(coordinate => coordinate.ToScaledCoordinate(multipliers.Units)).ToArray();
            var positions = scaled.Select(coordinate => new GeoPosition(coordinate.Y, coordinate.X)).ToArray();
            return new S57FeatureGeometry(
                positions.Length == 1 ? S57FeatureGeometryKind.Point : S57FeatureGeometryKind.MultiPoint,
                positions, scaled.Select(coordinate => coordinate.ThirdCoordinate).ToArray(),
                Array.Empty<S57GeometryRing>());
        }

        throw new Iso8211Exception("An S-57 point node must contain one SG2D coordinate or one or more SG3D sounding tuples in a single encoding.");
    }

    private static S57FeatureGeometry BuildLine(
        S57FeatureObject feature, S57VectorRecordStore store, S57CoordinateMultipliers multipliers,
        long? compilationScale, S57ReferenceEllipsoid? referenceEllipsoid)
    {
        if (feature.SpatialPointers.Count == 0)
            throw new Iso8211Exception("An S-57 line feature must reference at least one edge.");
        var coordinates = new List<GeoPosition>();
        foreach (var featurePointer in feature.SpatialPointers)
        {
            if (featurePointer.Target.RecordNameCode != 130)
                throw new Iso8211Exception("An S-57 line feature must reference edge records.");
            var edgeCoordinates = BuildEdgeCoordinates(
                store.Get(featurePointer.Target), store, multipliers,
                compilationScale, referenceEllipsoid);
            ApplyOrientation(edgeCoordinates, featurePointer.Orientation);
            AppendConnectedPath(coordinates, edgeCoordinates, "line");
        }

        if (coordinates.Count < 2)
            throw new Iso8211Exception("An S-57 line geometry must contain at least two coordinates.");
        return new S57FeatureGeometry(S57FeatureGeometryKind.LineString,
            coordinates, Array.Empty<decimal>(), Array.Empty<S57GeometryRing>());
    }

    private static S57FeatureGeometry BuildArea(
        S57FeatureObject feature, S57VectorRecordStore store, S57CoordinateMultipliers multipliers,
        long? compilationScale, S57ReferenceEllipsoid? referenceEllipsoid)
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
                faceRings.AddRange(BuildEdgeRings(edgePointers, store, multipliers,
                    compilationScale, referenceEllipsoid));
            }
            rings = faceRings;
        }
        else
        {
            if (feature.SpatialPointers.Any(pointer => pointer.Target.RecordNameCode != 130))
                throw new Iso8211Exception("An edge-based S-57 area feature must reference only edge records.");
            rings = BuildEdgeRings(feature.SpatialPointers, store, multipliers,
                compilationScale, referenceEllipsoid);
        }

        if (rings.Count == 0 || rings[0].Usage == S57PointerUsage.Interior)
            throw new Iso8211Exception("An S-57 area must encode an exterior boundary before interior boundaries.");
        ValidatePolygonRings(rings);

        var coordinates = rings.SelectMany(ring => ring.Coordinates).ToArray();
        return new S57FeatureGeometry(S57FeatureGeometryKind.Polygon,
            coordinates, Array.Empty<decimal>(), rings);
    }

    private static IReadOnlyList<S57GeometryRing> BuildEdgeRings(
        IReadOnlyList<S57FeatureSpatialPointer> edgePointers,
        S57VectorRecordStore store,
        S57CoordinateMultipliers multipliers,
        long? compilationScale,
        S57ReferenceEllipsoid? referenceEllipsoid)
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
                store.Get(featurePointer.Target), store, multipliers,
                compilationScale, referenceEllipsoid);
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
        S57VectorRecord edge, S57VectorRecordStore store, S57CoordinateMultipliers multipliers,
        long? compilationScale, S57ReferenceEllipsoid? referenceEllipsoid)
    {
        if (edge.Identifier.RecordNameCode != 130 ||
            edge.Coordinates3D.Count != 0 || edge.RealCoordinates3D.Count != 0 ||
            edge.Coordinates2D.Count != 0 && edge.RealCoordinates2D.Count != 0)
            throw new Iso8211Exception("An S-57 boundary must resolve to a 2-D edge vector record with one coordinate encoding.");

        if (edge.ArcCurves.Count != 0)
        {
            if (edge.Coordinates2D.Count != 0 || edge.RealCoordinates2D.Count != 0)
                throw new Iso8211Exception("S-57 ARCC curves are mutually exclusive with SG2D coordinate fields.");
            var curveCoordinates = BuildEllipsoidalCurveCoordinates(
                edge, multipliers, compilationScale, referenceEllipsoid);
            if (edge.Pointers.Count == 0)
                return curveCoordinates;
            var curveBeginnings = edge.Pointers.Where(pointer =>
                pointer.Topology == S57TopologyIndicator.BeginningNode).ToArray();
            var curveEndings = edge.Pointers.Where(pointer =>
                pointer.Topology == S57TopologyIndicator.EndNode).ToArray();
            if (curveBeginnings.Length != 1 || curveEndings.Length != 1)
                throw new Iso8211Exception("A curved S-57 edge must reference exactly one beginning and one end node.");
            var curvedPath = new List<GeoPosition>
            {
                GetConnectedNodePosition(store.Get(curveBeginnings[0].Target), multipliers)
            };
            curvedPath.AddRange(curveCoordinates);
            curvedPath.Add(GetConnectedNodePosition(store.Get(curveEndings[0].Target), multipliers));
            return curvedPath;
        }

        if (edge.Pointers.Count == 0)
        {
            if (edge.Coordinates2D.Count >= 2 && edge.RealCoordinates2D.Count == 0)
                return edge.Coordinates2D.Select(coordinate =>
                    coordinate.ToGeographicPosition(multipliers)).ToList();
            if (edge.RealCoordinates2D.Count >= 2 && edge.Coordinates2D.Count == 0)
            {
                RequireDirectAsciiMultipliers(multipliers, threeDimensional: false);
                return edge.RealCoordinates2D.Select(coordinate =>
                    coordinate.ToGeographicPosition(multipliers.Units)).ToList();
            }
            throw new Iso8211Exception("A spaghetti edge must contain at least two SG2D coordinates.");
        }

        var beginnings = edge.Pointers.Where(pointer =>
            pointer.Topology == S57TopologyIndicator.BeginningNode).ToArray();
        var endings = edge.Pointers.Where(pointer =>
            pointer.Topology == S57TopologyIndicator.EndNode).ToArray();
        if (beginnings.Length != 1 || endings.Length != 1)
            throw new Iso8211Exception("An S-57 edge must reference exactly one beginning and one end node.");

        var startNode = store.Get(beginnings[0].Target);
        var endNode = store.Get(endings[0].Target);
        var coordinates = new List<GeoPosition>
        {
            GetConnectedNodePosition(startNode, multipliers)
        };
        if (edge.Coordinates2D.Count != 0)
            coordinates.AddRange(edge.Coordinates2D.Select(
                coordinate => coordinate.ToGeographicPosition(multipliers)));
        else if (edge.RealCoordinates2D.Count != 0)
        {
            RequireDirectAsciiMultipliers(multipliers, threeDimensional: false);
            coordinates.AddRange(edge.RealCoordinates2D.Select(
                coordinate => coordinate.ToGeographicPosition(multipliers.Units)));
        }
        coordinates.Add(GetConnectedNodePosition(endNode, multipliers));
        return coordinates;
    }

    private static List<GeoPosition> BuildEllipsoidalCurveCoordinates(
        S57VectorRecord edge,
        S57CoordinateMultipliers multipliers,
        long? compilationScale,
        S57ReferenceEllipsoid? referenceEllipsoid)
    {
        if (compilationScale is null || referenceEllipsoid is null)
            throw new NotSupportedException("S-57 ellipsoidal curve geometry requires DSPM compilation scale and an explicit reference ellipsoid.");
        var result = new List<GeoPosition>();
        foreach (var definition in edge.ArcCurves)
        {
            if (definition.Type != S57ArcCurveType.ArcThreePointCentre ||
                definition.Surface != S57ConstructionSurface.Ellipsoidal)
                throw new NotSupportedException("Geometry construction currently supports only ellipsoidal three-point circular arcs; planar curves require a projection pipeline.");
            var paths = S57EllipsoidalArcInterpolator.Interpolate(
                definition, compilationScale.Value,
                multipliers.CoordinateMultiplier, referenceEllipsoid);
            foreach (var path in paths)
            {
                var converted = path.Select(point =>
                    new GeoPosition(point.LatitudeDegrees, point.LongitudeDegrees)).ToArray();
                if (converted.Length < 2)
                    throw new Iso8211Exception("An S-57 curve segment must contain at least two interpolated coordinates.");
                if (result.Count != 0)
                {
                    if (result[^1] != converted[0])
                        throw new Iso8211Exception("Consecutive S-57 curve segments do not share a common endpoint.");
                    result.AddRange(converted.Skip(1));
                }
                else
                {
                    result.AddRange(converted);
                }
            }
        }
        if (result.Count < 2)
            throw new Iso8211Exception("An S-57 curved edge must contain at least two coordinates.");
        return result;
    }

    private static GeoPosition GetConnectedNodePosition(
        S57VectorRecord node, S57CoordinateMultipliers multipliers)
    {
        if (node.Identifier.RecordNameCode != 120 ||
            node.Coordinates3D.Count != 0 || node.RealCoordinates3D.Count != 0)
            throw new Iso8211Exception("An S-57 edge endpoint must resolve to a connected node with one SG2D coordinate.");
        if (node.Coordinates2D.Count == 1 && node.RealCoordinates2D.Count == 0)
            return node.Coordinates2D[0].ToGeographicPosition(multipliers);
        if (node.RealCoordinates2D.Count == 1 && node.Coordinates2D.Count == 0)
        {
            RequireDirectAsciiMultipliers(multipliers, threeDimensional: false);
            return node.RealCoordinates2D[0].ToGeographicPosition(multipliers.Units);
        }
        throw new Iso8211Exception("An S-57 edge endpoint must contain exactly one SG2D coordinate in a single encoding.");
    }

    private static void RequireDirectAsciiMultipliers(
        S57CoordinateMultipliers multipliers, bool threeDimensional)
    {
        if (multipliers.CoordinateMultiplier != 1 ||
            (threeDimensional && multipliers.SoundingMultiplier != 1))
            throw new NotSupportedException("ASCII real coordinates are currently supported only with direct values (DSPM COMF=1 and, for SG3D, SOMF=1); scaled ASCII integer coordinates are not inferred.");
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

    private static void ValidatePolygonRings(IReadOnlyList<S57GeometryRing> rings)
    {
        var exteriors = new List<(S57GeometryRing Ring, Point2[] Points)>();
        var interiors = new List<(S57GeometryRing Ring, Point2[] Points)>();
        foreach (var ring in rings)
        {
            var points = Unwrap(ring.Coordinates);
            var area = SignedArea(points);
            if (!double.IsFinite(area) || Math.Abs(area) < 1e-12)
                throw new Iso8211Exception("An S-57 polygon ring has zero or invalid signed area.");
            if (ring.Usage == S57PointerUsage.Interior && area <= 0)
                throw new Iso8211Exception("An S-57 interior boundary must be counter-clockwise.");
            if ((ring.Usage is S57PointerUsage.Exterior or S57PointerUsage.ExteriorTruncated) && area >= 0)
                throw new Iso8211Exception("An S-57 exterior boundary must be clockwise.");
            ValidateSimpleRing(points);
            if (ring.Usage == S57PointerUsage.Interior)
                interiors.Add((ring, points));
            else
                exteriors.Add((ring, points));
        }

        foreach (var interior in interiors)
        {
            var contained = exteriors.Any(exterior =>
            {
                var aligned = AlignLongitudes(interior.Points, exterior.Points);
                return !RingsIntersect(exterior.Points, aligned) &&
                    PointInRing(aligned[0], exterior.Points);
            });
            if (!contained)
                throw new Iso8211Exception("An S-57 interior boundary must be fully contained by a non-intersecting exterior boundary.");
        }
    }

    private readonly record struct Point2(double X, double Y);

    private static Point2[] Unwrap(IReadOnlyList<GeoPosition> coordinates)
    {
        var result = new Point2[coordinates.Count];
        result[0] = new Point2(coordinates[0].LongitudeDegrees, coordinates[0].LatitudeDegrees);
        for (var i = 1; i < coordinates.Count; i++)
        {
            var longitude = coordinates[i].LongitudeDegrees;
            while (longitude - result[i - 1].X > 180) longitude -= 360;
            while (longitude - result[i - 1].X < -180) longitude += 360;
            result[i] = new Point2(longitude, coordinates[i].LatitudeDegrees);
        }
        return result;
    }

    private static Point2[] AlignLongitudes(Point2[] candidate, Point2[] reference)
    {
        var candidateMean = candidate.Take(candidate.Length - 1).Average(point => point.X);
        var referenceMean = reference.Take(reference.Length - 1).Average(point => point.X);
        var shift = 360 * Math.Round((referenceMean - candidateMean) / 360);
        return candidate.Select(point => new Point2(point.X + shift, point.Y)).ToArray();
    }

    private static double SignedArea(IReadOnlyList<Point2> points)
    {
        var area = 0d;
        for (var i = 0; i < points.Count - 1; i++)
            area += points[i].X * points[i + 1].Y - points[i + 1].X * points[i].Y;
        return area / 2;
    }

    private static void ValidateSimpleRing(IReadOnlyList<Point2> points)
    {
        var edgeCount = points.Count - 1;
        for (var i = 0; i < edgeCount; i++)
        {
            for (var j = i + 1; j < edgeCount; j++)
            {
                if (j == i + 1 || (i == 0 && j == edgeCount - 1))
                    continue;
                if (SegmentsIntersect(points[i], points[i + 1], points[j], points[j + 1]))
                    throw new Iso8211Exception("An S-57 polygon ring self-intersects.");
            }
        }
    }

    private static bool RingsIntersect(IReadOnlyList<Point2> first, IReadOnlyList<Point2> second)
    {
        for (var i = 0; i < first.Count - 1; i++)
        for (var j = 0; j < second.Count - 1; j++)
            if (SegmentsIntersect(first[i], first[i + 1], second[j], second[j + 1]))
                return true;
        return false;
    }

    private static bool PointInRing(Point2 point, IReadOnlyList<Point2> ring)
    {
        var inside = false;
        for (var i = 0; i < ring.Count - 1; i++)
        {
            var a = ring[i];
            var b = ring[i + 1];
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static bool SegmentsIntersect(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        const double epsilon = 1e-12;
        static double Cross(Point2 p, Point2 q, Point2 r) =>
            (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        bool OnSegment(Point2 p, Point2 q, Point2 r) =>
            q.X >= Math.Min(p.X, r.X) - epsilon && q.X <= Math.Max(p.X, r.X) + epsilon &&
            q.Y >= Math.Min(p.Y, r.Y) - epsilon && q.Y <= Math.Max(p.Y, r.Y) + epsilon;

        var abC = Cross(a, b, c);
        var abD = Cross(a, b, d);
        var cdA = Cross(c, d, a);
        var cdB = Cross(c, d, b);
        if (((abC > epsilon && abD < -epsilon) || (abC < -epsilon && abD > epsilon)) &&
            ((cdA > epsilon && cdB < -epsilon) || (cdA < -epsilon && cdB > epsilon)))
            return true;
        return Math.Abs(abC) <= epsilon && OnSegment(a, c, b) ||
            Math.Abs(abD) <= epsilon && OnSegment(a, d, b) ||
            Math.Abs(cdA) <= epsilon && OnSegment(c, a, d) ||
            Math.Abs(cdB) <= epsilon && OnSegment(c, b, d);
    }

    private static S57GeometryRing FinalizeRing(
        S57PointerUsage usage, IReadOnlyList<GeoPosition> coordinates)
    {
        if (coordinates.Count < 4 || coordinates[0] != coordinates[^1])
            throw new Iso8211Exception("S-57 area boundaries must be explicitly closed and contain at least three distinct vertices.");
        return new S57GeometryRing(usage, coordinates.ToArray());
    }
}
