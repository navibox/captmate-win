namespace CaptMate.Core.S57;

/// <summary>Builds a feature object from the decoded fields of one ISO 8211 record.</summary>
public sealed class FeatureObjectBuilder
{
    private FeatureRecordIdentifier? _frid;
    private FeatureObjectIdentifier? _foid;
    private readonly List<S57Attribute> _attributes = [];

    public FeatureObjectBuilder WithFrid(FeatureRecordIdentifier frid)
    {
        _frid = frid ?? throw new ArgumentNullException(nameof(frid));
        return this;
    }

    public FeatureObjectBuilder WithFoid(FeatureObjectIdentifier? foid)
    {
        if (_foid is not null && foid is not null && _foid != foid)
            throw new InvalidOperationException("A feature object cannot be assigned conflicting FOID values.");
        _foid = foid;
        return this;
    }

    public FeatureObjectBuilder AddAttf(ReadOnlySpan<byte> field, System.Text.Encoding? encoding = null)
    {
        _attributes.AddRange(AttributeFieldDecoder.DecodeAttf(field, encoding));
        return this;
    }

    public FeatureObjectBuilder AddNatf(ReadOnlySpan<byte> field, System.Text.Encoding? encoding = null)
    {
        _attributes.AddRange(AttributeFieldDecoder.DecodeNatf(field, encoding));
        return this;
    }

    public FeatureObject Build()
    {
        if (_frid is null)
            throw new InvalidOperationException("FRID is required to build a feature object.");

        var feature = new FeatureObject(_frid, _foid);
        feature.AddAttributes(_attributes);
        return feature;
    }
}
