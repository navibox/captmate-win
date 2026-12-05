namespace CaptMate.Core.S57;

/// <summary>Baseline S-52-oriented portrayal rules; not the official S-52 Presentation Library.</summary>
public enum S52ColorScheme { Day, Dusk, Night }
public enum S52SymbolShape { None, Circle, Star, Cross, Diamond }

public sealed record S52FeatureStyle(uint FillArgb, uint LineArgb, double LineWidth, uint SymbolArgb, double SymbolRadius, int DisplayPriority)
{
    /// <summary>Suggested marker geometry for point features. Renderers may scale it to the display density.</summary>
    public S52SymbolShape SymbolShape { get; init; } = SymbolRadius > 0 ? S52SymbolShape.Circle : S52SymbolShape.None;
}

public static class S52Portrayal
{
    public const ushort Coastline = 30, DepthArea = 42, DepthContour = 43, LandArea = 71, Lights = 75, Sounding = 129, Wrecks = 159;

    private sealed record Palette(uint Water, uint Land, uint Coast, uint Depth, uint Contour, uint Danger, uint Text);

    private static Palette GetPalette(S52ColorScheme scheme) => scheme switch
    {
        S52ColorScheme.Night => new(0xFF000B18u, 0xFF17130Fu, 0xFFB6A58Au, 0xFF102A42u, 0xFF41647Au, 0xFFFF765Cu, 0xFFE6D8B8u),
        S52ColorScheme.Dusk => new(0xFF243642u, 0xFF51483Au, 0xFFC3B28Fu, 0xFF29495Au, 0xFF7795A0u, 0xFFFF9A72u, 0xFFE6D8B8u),
        _ => new(0xFFD5E8F0u, 0xFFE8D9B5u, 0xFF625D4Du, 0xFFB9D8E8u, 0xFF668FA3u, 0xFFB33B32u, 0xFF263746u)
    };

    /// <summary>Returns the water/background colour for the selected display palette.</summary>
    public static uint GetBackgroundArgb(S52ColorScheme scheme = S52ColorScheme.Day) => GetPalette(scheme).Water;

    public static S52FeatureStyle Resolve(ushort objectClass, byte primitive, S52ColorScheme scheme = S52ColorScheme.Day)
    {
        var p = GetPalette(scheme);
        return objectClass switch
        {
            DepthArea => new(p.Depth, p.Contour, .6, p.Text, 0, 10),
            LandArea => new(p.Land, p.Coast, 1, p.Text, 0, 20),
            Coastline => new(0, p.Coast, 1.5, p.Coast, 0, 50),
            DepthContour => new(0, p.Contour, 1, p.Contour, 0, 45),
            Sounding => new(0, p.Text, .8, p.Text, 2.2, 80),
            Lights => new S52FeatureStyle(0, p.Danger, 1, p.Danger, 4, 90) { SymbolShape = S52SymbolShape.Star },
            Wrecks => new S52FeatureStyle(0, p.Danger, 1.2, p.Danger, 3.2, 85) { SymbolShape = S52SymbolShape.Cross },
            _ => primitive switch
            {
                1 => new(0, p.Text, .8, p.Text, 2.5, 60),
                2 => new(0, p.Contour, 1, p.Contour, 0, 40),
                3 => new(p.Water, p.Coast, .8, p.Text, 0, 30),
                _ => new(0, p.Text, .8, p.Text, 0, 0)
            }
        };
    }
}