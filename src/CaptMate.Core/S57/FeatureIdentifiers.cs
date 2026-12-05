namespace CaptMate.Core.S57;

/// <summary>Feature record identifier (FRID) fields defined by S-57.</summary>
public sealed record FeatureRecordIdentifier(
    byte RecordName,
    uint RecordId,
    byte Primitive,
    byte Group,
    ushort ObjectClass,
    ushort RecordVersion,
    byte UpdateInstruction);

/// <summary>Long feature identifier (FOID) fields defined by S-57.</summary>
public sealed record FeatureObjectIdentifier(
    ushort Agency,
    uint FeatureId,
    ushort Subdivision);

/// <summary>One decoded S-57 attribute, retaining its source tag and raw value.</summary>
public sealed record S57Attribute(
    ushort Code,
    string Value,
    string SourceTag,
    ReadOnlyMemory<byte> RawValue);
