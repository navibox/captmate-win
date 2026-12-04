using CaptMate.Core.Models;

namespace CaptMate.Core.Parsing;

/// <summary>
/// Connects raw NMEA lines to AIS fragment assembly and payload decoding.
/// Non-AIS NMEA sentences are ignored; malformed AIS input is returned as a diagnostic.
/// </summary>
public sealed class AisNmeaProcessor
{
    private readonly AisMessageAssembler _assembler;

    public AisNmeaProcessor(AisMessageAssembler? assembler = null)
    {
        _assembler = assembler ?? new AisMessageAssembler();
    }

    public AisProcessingResult ProcessLine(
        string line,
        string sourceId,
        DateTimeOffset? receivedAt = null)
    {
        if (!Nmea0183Parser.TryParse(line, out var sentence, out var parseError, sourceId, receivedAt))
            return new AisProcessingResult(false, false, null, null, parseError);

        if (sentence!.Formatter is not ("VDM" or "VDO"))
            return new AisProcessingResult(false, false, null, null, null);

        if (!_assembler.TryAdd(sentence, out var assembled, out var assemblyError))
            return new AisProcessingResult(
                true, false, null, sentence.ChecksumStatus, assemblyError);

        if (!AisPayloadDecoder.TryDecode(assembled!, out var decoded, out var decodeError))
            return new AisProcessingResult(
                true, true, null, sentence.ChecksumStatus, decodeError);

        return new AisProcessingResult(
            true, true, decoded, sentence.ChecksumStatus, null);
    }
}

public sealed record AisProcessingResult(
    bool IsAisSentence,
    bool IsCompleteMessage,
    AisDecodedMessage? DecodedMessage,
    NmeaChecksumStatus? ChecksumStatus,
    string? Error);
