namespace CaptMate.Core.S57;

public sealed class ChartDataset
{
    private readonly Dictionary<uint, FeatureObject> _features = [];
    private readonly Dictionary<uint, SpatialObject> _spatialObjects = [];

    public string? DatasetName { get; init; }
    public ChartDisplayParameters DisplayParameters { get; internal set; } = new(10000000, 10);
    public IReadOnlyDictionary<uint, FeatureObject> Features => _features;
    public IReadOnlyDictionary<uint, SpatialObject> SpatialObjects => _spatialObjects;

    public void AddFeature(FeatureObject feature) => _features[feature.Frid.RecordId] = feature;
    public void AddSpatialObject(SpatialObject spatial) => _spatialObjects[spatial.Identifier.RecordId] = spatial;

    public IEnumerable<FeatureObject> FindByObjectClass(ushort objectClass) =>
        _features.Values.Where(feature => feature.Frid.ObjectClass == objectClass);

    public IEnumerable<FeatureObject> FindByAttribute(ushort attributeCode, string value) =>
        _features.Values.Where(feature => feature.FindAttributes(attributeCode)
            .Any(attribute => string.Equals(attribute.Value, value, StringComparison.OrdinalIgnoreCase)));
}
