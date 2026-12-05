namespace CaptMate.Core.Enc;

public sealed record S57ResolvedFeaturePointer(
    string SourceDataSetName, S57FeatureObject SourceFeature,
    S57FeatureFeaturePointer Pointer, string TargetDataSetName, S57FeatureObject TargetFeature);

public sealed record S57UnresolvedFeaturePointer(
    string SourceDataSetName, S57FeatureObject SourceFeature, S57FeatureFeaturePointer Pointer);

public sealed record S57UnclassifiedCollectionFeature(
    string DataSetName, S57FeatureObject Feature);

public sealed record S57ExchangeSetCollection(
    IReadOnlyList<S57ExchangeSet> Cells,
    IReadOnlyList<S57ResolvedFeaturePointer> ResolvedFeaturePointers,
    IReadOnlyList<S57UnresolvedFeaturePointer> UnresolvedFeaturePointers,
    IReadOnlyList<S57UnclassifiedCollectionFeature> UnclassifiedCollectionFeatures);

/// <summary>
/// Resolves feature-to-feature LNAM pointers across a loaded set of ENC cells.
/// Missing target cells remain explicitly unresolved; FOID collisions are rejected.
/// An edition-matched object catalogue enables collection-object validation.
/// </summary>
public static class S57ExchangeSetCollectionResolver
{
    public static S57ExchangeSetCollection Resolve(
        IEnumerable<S57ExchangeSet> cells, S57AttributeCatalogue? catalogue = null)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var cellList = cells.ToArray();
        if (cellList.Length == 0)
            throw new ArgumentException("At least one S-57 base cell is required.", nameof(cells));

        var dataSetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var featuresById = new Dictionary<S57FeatureObjectIdentifier,
            (S57ExchangeSet Cell, S57FeatureObject Feature)>();
        var unclassified = new List<S57UnclassifiedCollectionFeature>();

        foreach (var cell in cellList)
        {
            ArgumentNullException.ThrowIfNull(cell);
            var dataSetName = cell.DataSetIdentification.DataSetName;
            if (string.IsNullOrWhiteSpace(dataSetName) || !dataSetNames.Add(dataSetName))
                throw new Iso8211Exception("S-57 exchange-set collection contains an empty or duplicate DSNM.");
            foreach (var feature in cell.Features)
            {
                S57FeatureRelationshipValidator.Validate(feature);
                if (!featuresById.TryAdd(feature.FeatureIdentifier, (cell, feature)))
                    throw new Iso8211Exception($"Duplicate FOID {feature.FeatureIdentifier} exists across the loaded S-57 cells.");

                var objectClass = catalogue?.FindObjectClass(feature.ObjectClassCode);
                if (objectClass?.Category == S57ObjectClassCategory.Collection)
                {
                    S57FeatureRelationshipValidator.ValidateCollectionFeature(feature);
                }
                else if (feature.Primitive == S57FeaturePrimitive.NoGeometry &&
                    feature.FeaturePointers.Count > 0 && (objectClass is null || objectClass.Category is null))
                {
                    unclassified.Add(new S57UnclassifiedCollectionFeature(dataSetName, feature));
                }
            }
        }

        var resolved = new List<S57ResolvedFeaturePointer>();
        var unresolved = new List<S57UnresolvedFeaturePointer>();
        foreach (var cell in cellList)
        foreach (var feature in cell.Features)
        foreach (var pointer in feature.FeaturePointers)
        {
            if (featuresById.TryGetValue(pointer.Target, out var target))
            {
                resolved.Add(new S57ResolvedFeaturePointer(cell.DataSetIdentification.DataSetName,
                    feature, pointer, target.Cell.DataSetIdentification.DataSetName, target.Feature));
            }
            else
            {
                unresolved.Add(new S57UnresolvedFeaturePointer(
                    cell.DataSetIdentification.DataSetName, feature, pointer));
            }
        }

        return new S57ExchangeSetCollection(Array.AsReadOnly(cellList),
            Array.AsReadOnly(resolved.ToArray()), Array.AsReadOnly(unresolved.ToArray()),
            Array.AsReadOnly(unclassified.ToArray()));
    }
}