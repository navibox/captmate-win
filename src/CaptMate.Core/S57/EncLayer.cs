namespace CaptMate.Core.S57;

public sealed record EncLayer(
    ushort ObjectClass,
    string Acronym,
    string DisplayName,
    bool IsVisible = true,
    int ZOrder = 0);

public sealed class EncLayerCatalog
{
    private readonly Dictionary<ushort, EncLayer> _layers = [];

    public IReadOnlyCollection<EncLayer> Layers => _layers.Values;

    public EncLayer GetOrAdd(ushort objectClass)
    {
        if (_layers.TryGetValue(objectClass, out var layer))
            return layer;
        layer = new EncLayer(objectClass, $"OBJL_{objectClass}", $"Object class {objectClass}", true, objectClass);
        _layers.Add(objectClass, layer);
        return layer;
    }

    public bool TryGet(ushort objectClass, out EncLayer layer) =>
        _layers.TryGetValue(objectClass, out layer!);
}
