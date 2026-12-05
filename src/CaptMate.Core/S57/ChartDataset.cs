namespace CaptMate.Core.S57;

public sealed class ChartDataset
{
    private readonly Dictionary<uint, FeatureObject> _features = [];
    private readonly Dictionary<SpatialObjectKey, SpatialObject> _spatialObjects = [];
    private readonly List<string> _securityWarnings = [];
    public string? DatasetName { get; init; }
    public ushort? Edition { get; internal set; }
    public ushort? UpdateNumber { get; internal set; }
    public ChartDisplayParameters DisplayParameters { get; internal set; } = new(10000000, 10);
    public IReadOnlyDictionary<uint, FeatureObject> Features => _features;
    public IReadOnlyDictionary<SpatialObjectKey, SpatialObject> SpatialObjects => _spatialObjects;
    public IReadOnlyList<string> SecurityWarnings => _securityWarnings;
    public void AddSecurityWarning(string warning)
    {
        if (!string.IsNullOrWhiteSpace(warning) && !_securityWarnings.Contains(warning))
            _securityWarnings.Add(warning);
    }
    public void AddFeature(FeatureObject feature) => _features[feature.Frid.RecordId] = feature;
    public void AddSpatialObject(SpatialObject spatial) => _spatialObjects[new SpatialObjectKey(spatial.Identifier.RecordName, spatial.Identifier.RecordId)] = spatial;
    public void ApplyFeatureUpdate(FeatureObject feature)
    {
        switch (feature.Frid.UpdateInstruction)
        {
            case 1: case 3: AddFeature(feature); break;
            case 2: _features.Remove(feature.Frid.RecordId); break;
            default: throw new InvalidDataException($"Unsupported feature update instruction {feature.Frid.UpdateInstruction}.");
        }
    }
    public void ApplySpatialUpdate(SpatialObject spatial)
    {
        var key = new SpatialObjectKey(spatial.Identifier.RecordName, spatial.Identifier.RecordId);
        switch (spatial.Identifier.UpdateInstruction)
        {
            case 1: case 3: AddSpatialObject(spatial); break;
            case 2: _spatialObjects.Remove(key); break;
            default: throw new InvalidDataException($"Unsupported spatial update instruction {spatial.Identifier.UpdateInstruction}.");
        }
    }

    internal ChartDataset CloneForUpdate()
    {
        var clone = new ChartDataset
        {
            DatasetName = DatasetName,
            Edition = Edition,
            UpdateNumber = UpdateNumber,
            DisplayParameters = DisplayParameters
        };
        foreach (var feature in _features.Values)
        {
            var copy = new FeatureObject(feature.Frid, feature.Foid);
            copy.AddAttributes(feature.Attributes);
            copy.AddSpatialReferences(feature.SpatialReferences);
            clone.AddFeature(copy);
        }
        foreach (var spatial in _spatialObjects.Values)
            clone.AddSpatialObject(spatial);
        foreach (var warning in _securityWarnings)
            clone.AddSecurityWarning(warning);
        return clone;
    }

    /// <summary>Builds independent coordinate sequences for each FSPT reference.
    /// Keeping parts separate avoids drawing artificial straight connectors between
    /// disconnected rings/edges and allows compound areas to use an even-odd fill.</summary>
    public IReadOnlyList<IReadOnlyList<GeoCoordinate>> BuildGeometryParts(FeatureObject feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        var parts = new List<IReadOnlyList<GeoCoordinate>>();
        foreach (var reference in feature.SpatialReferences)
        {
            var points = BuildSpatialGeometry(
                new SpatialObjectKey(reference.RecordName, reference.RecordId),
                new HashSet<SpatialObjectKey>());
            if (reference.Orientation == 2) points.Reverse();
            if (points.Count > 0) parts.Add(points);
        }
        return parts;
    }

    public IReadOnlyList<GeoCoordinate> BuildGeometry(FeatureObject feature) =>
        BuildGeometryParts(feature).SelectMany(part => part).ToArray();

    private List<GeoCoordinate> BuildSpatialGeometry(SpatialObjectKey key, HashSet<SpatialObjectKey> visited)
    {
        var result = new List<GeoCoordinate>();
        if (!visited.Add(key) || !_spatialObjects.TryGetValue(key, out var spatial)) return result;
        // VRPT order is significant for face boundary traversal; sorting by topology
        // destroys the encoded edge sequence around a face.
        var references = spatial.ConnectedReferences.ToArray();
        if (spatial.Identifier.Primitive == SpatialRecordType.Edge)
        {
            var begin = references.FirstOrDefault(r => r.Topology == 1);
            var end = references.LastOrDefault(r => r.Topology == 2);
            if (begin is not null)
            {
                var points = BuildSpatialGeometry(new SpatialObjectKey(begin.RecordName, begin.RecordId), visited);
                if (begin.Orientation == 2) points.Reverse();
                AppendDistinct(result, points);
            }
            AppendDistinct(result, spatial.Coordinates);
            if (end is not null)
            {
                var points = BuildSpatialGeometry(new SpatialObjectKey(end.RecordName, end.RecordId), visited);
                if (end.Orientation == 2) points.Reverse();
                AppendDistinct(result, points);
            }
        }
        else if (spatial.Identifier.Primitive == SpatialRecordType.Face)
        {
            foreach (var reference in references)
            {
                var points = BuildSpatialGeometry(new SpatialObjectKey(reference.RecordName, reference.RecordId), visited);
                if (reference.Orientation == 2) points.Reverse();
                AppendDistinct(result, points);
            }
            AppendDistinct(result, spatial.Coordinates);
        }
        else AppendDistinct(result, spatial.Coordinates);
        visited.Remove(key);
        return result;
    }

    // S-57 edge geometry often repeats the endpoint coordinates already supplied
    // by connected-node references. Collapse only adjacent duplicates: non-adjacent
    // repeats can be meaningful for closed rings and must remain intact.
    private static void AppendDistinct(List<GeoCoordinate> target, IEnumerable<GeoCoordinate> source)
    {
        foreach (var point in source)
            if (target.Count == 0 || target[^1] != point)
                target.Add(point);
    }

    public IEnumerable<FeatureObject> FindByObjectClass(ushort objectClass) =>
        _features.Values.Where(feature => feature.Frid.ObjectClass == objectClass);
    public IEnumerable<FeatureObject> FindByAttribute(ushort attributeCode, string value) =>
        _features.Values.Where(feature => feature.FindAttributes(attributeCode)
            .Any(attribute => string.Equals(attribute.Value, value, StringComparison.OrdinalIgnoreCase)));
    public IEnumerable<FeatureObject> SearchAttributes(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        return _features.Values.Where(feature => feature.Attributes.Any(attribute =>
            attribute.Value.Contains(query, StringComparison.OrdinalIgnoreCase)));
    }
}