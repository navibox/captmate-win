namespace CaptMate.Core.S57;

/// <summary>
/// Domain model joining the FRID, FOID and decoded attribute fields belonging
/// to one S-57 feature record.
/// </summary>
public sealed class FeatureObject
{
    private readonly List<S57Attribute> _attributes = [];
    private readonly List<FeatureSpatialReference> _spatialReferences = [];

    public FeatureObject(FeatureRecordIdentifier frid, FeatureObjectIdentifier? foid = null)
    {
        Frid = frid ?? throw new ArgumentNullException(nameof(frid));
        Foid = foid;
    }

    public FeatureRecordIdentifier Frid { get; }
    public FeatureObjectIdentifier? Foid { get; private set; }
    public IReadOnlyList<S57Attribute> Attributes => _attributes;
    public IReadOnlyList<FeatureSpatialReference> SpatialReferences => _spatialReferences;

    public void SetFoid(FeatureObjectIdentifier foid)
    {
        ArgumentNullException.ThrowIfNull(foid);
        if (Foid is not null && Foid != foid)
            throw new InvalidOperationException("A feature object cannot be assigned conflicting FOID values.");
        Foid = foid;
    }

    public void AddSpatialReferences(IEnumerable<FeatureSpatialReference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        _spatialReferences.AddRange(references);
    }

    public void AddAttributes(IEnumerable<S57Attribute> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        _attributes.AddRange(attributes);
    }

    public IEnumerable<S57Attribute> FindAttributes(ushort code) =>
        _attributes.Where(attribute => attribute.Code == code);
}
