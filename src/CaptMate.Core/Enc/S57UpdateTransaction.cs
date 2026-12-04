namespace CaptMate.Core.Enc;

/// <summary>
/// Applies feature and vector updates as one copy-on-write cell transaction.
/// Cross-feature and vector-pointer references are checked only after both
/// record classes have been updated, so an update may safely retarget a
/// reference within the same transaction.
/// </summary>
public static class S57UpdateTransaction
{
    public static S57ExchangeSet Apply(
        S57ExchangeSet baseCell,
        IEnumerable<S57FeatureUpdate> featureUpdates,
        IEnumerable<S57VectorUpdate> vectorUpdates)
    {
        ArgumentNullException.ThrowIfNull(baseCell);
        ArgumentNullException.ThrowIfNull(featureUpdates);
        ArgumentNullException.ThrowIfNull(vectorUpdates);

        var features = S57FeatureUpdateTransaction.Apply(
            baseCell.Features, featureUpdates);
        var spatialRecords = S57VectorUpdateTransaction.Apply(
            baseCell.SpatialRecords, vectorUpdates);
        var spatialStore = new S57VectorRecordStore(spatialRecords);

        foreach (var feature in features)
            foreach (var pointer in feature.SpatialPointers)
                _ = spatialStore.Get(pointer.Target);

        var count = checked(1 + features.Count + spatialRecords.Count +
            baseCell.UnclassifiedRecords.Count);
        return baseCell with
        {
            Features = features,
            SpatialRecords = spatialRecords,
            DataRecordCount = count
        };
    }
}
