namespace CaptMate.Core.Models;

public enum DataQuality
{
    Valid,
    Estimated,
    Invalid,
    Stale,
    Unavailable
}

public sealed record DataValue<T>(
    T Value,
    DateTimeOffset ReceivedAt,
    string SourceId,
    DataQuality Quality = DataQuality.Valid)
{
    public bool IsUsable => Quality is DataQuality.Valid or DataQuality.Estimated;

    public bool IsStale(DateTimeOffset now, TimeSpan maximumAge) =>
        now - ReceivedAt > maximumAge;
}
