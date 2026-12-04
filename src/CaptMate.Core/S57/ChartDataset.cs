namespace CaptMate.Core.S57;

public sealed class ChartDataset
{
    private readonly Dictionary<uint, FeatureObject> _features = [];
    private readonly Dictionary<SpatialObjectKey, SpatialObject> _spatialObjects = [];

    public string? DatasetName { get; init; }
    public ChartDisplayParameters DisplayParameters { get; internal set; } = new(10000000, 10);
    public IReadOnlyDictionary<uint, FeatureObject> Features => _features;
    public IReadOnlyDictionary<SpatialObjectKey, SpatialObject> SpatialObjects => _spatialObjects;

    public void AddFeature(FeatureObject feature) => _features[feature.Frid.RecordId] = feature;
    public void AddSpatialObject(SpatialObject spatial) => _spatialObjects[new SpatialObjectKey(spatial.Identifier.RecordName, spatial.Identifier.RecordId)] = spatial;

    public IReadOnlyList<GeoCoordinate> BuildGeometry(FeatureObject feature)
    {
        var result = new List<GeoCoordinate>();
        foreach (var reference in feature.SpatialReferences)
        {
            if (!_spatialObjects.TryGetValue(new SpatialObjectKey(reference.RecordName, reference.RecordId), out var spatial))
                continue;
            var points = spatial.Coordinates;
            if (reference.Orientation == 2)
            {
                for (var i = points.Count - 1; i >= 0; i--) result.Add(points[i]);
            }
            else result.AddRange(points);
        }
        return result;
    }

    public IEnumerable<FeatureObject> FindByObjectClass(ushort objectClass) =>
        _features.Values.Where(feature => feature.Frid.ObjectClass == objectClass);

    public IEnumerable<FeatureObject> FindByAttribute(ushort attributeCode, string value) =>
        _features.Values.Where(feature => feature.FindAttributes(attributeCode)
            .Any(attribute => string.Equals(attribute.Value, value, StringComparison.OrdinalIgnoreCase)));
}
