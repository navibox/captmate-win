namespace CaptMate.Core.Iso8211;

public sealed record Iso8211DirectoryEntry(string Tag, int Length, int Position);

public sealed record Iso8211Field(string Tag, ReadOnlyMemory<byte> Data)
{
    public ReadOnlySpan<byte> Span => Data.Span;
}

public sealed record Iso8211Record(
    int RecordLength,
    int BaseAddress,
    int FieldControlLength,
    IReadOnlyList<Iso8211DirectoryEntry> Directory,
    IReadOnlyDictionary<string, Iso8211Field> Fields)
{
    public char LeaderIdentifier { get; init; }
    public bool TryGetField(string tag, out Iso8211Field field) =>
        Fields.TryGetValue(tag, out field!);

    public Iso8211Field GetRequiredField(string tag) =>
        Fields.TryGetValue(tag, out var field)
            ? field
            : throw new InvalidDataException($"ISO 8211 field '{tag}' is missing.");
}
