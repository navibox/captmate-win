namespace CaptMate.Core.Models;

public enum NmeaChecksumStatus
{
    NotPresent,
    Valid,
    Invalid
}

public sealed record NmeaSentence(
    string Raw,
    string TalkerId,
    string Formatter,
    IReadOnlyList<string> Fields,
    NmeaChecksumStatus ChecksumStatus,
    DateTimeOffset ReceivedAt,
    string SourceId);
