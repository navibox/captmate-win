namespace CaptMate.Core.S57;

/// <summary>Baseline S-52-oriented portrayal rules; not the official S-52 Presentation Library.</summary>
public enum S52ColorScheme { Day, Dusk, Night }
public enum S52SymbolShape { None, Circle, Star, Cross, Diamond }
public enum S52DepthBand { Unknown, VeryShallow, Shallow, SafetyBand, Deep }

/// <summary>
/// User display parameters used by the simplified depth-area portrayal.
/// These are presentation preferences, not a substitute for the official S-52
/// Presentation Library or the vessel's approved under-keel-clearance policy.
/// </summary>
public sealed record S52DisplaySettings
{
    public S52DisplaySettings(double safetyDepthMeters = 5, double shallowDepthMeters = 2)
    {
        if (!double.IsFinite(safetyDepthMeters) || safetyDepthMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(safetyDepthMeters));
        if (!double.IsFinite(shallowDepthMeters) || shallowDepthMeters < 0 ||
            shallowDepthMeters >= safetyDepthMeters)
            throw new ArgumentOutOfRangeException(nameof(shallowDepthMeters));
        SafetyDepthMeters = safetyDepthMeters;
        ShallowDepthMeters = shallowDepthMeters;
    }

    public double SafetyDepthMeters { get; }
    public double ShallowDepthMeters { get; }
    public static S52DisplaySettings Default { get; } = new();
}

public sealed record S52FeatureStyle(uint FillArgb, uint LineArgb, double LineWidth, uint SymbolArgb, double SymbolRadius, int DisplayPriority)
{
    /// <summary>Suggested marker geometry for point features. Renderers may scale it to the display density.</summary>
    public S52SymbolShape SymbolShape { get; init; } = SymbolRadius > 0 ? S52SymbolShape.Circle : S52SymbolShape.None;
    public S52DepthBand DepthBand { get; init; } = S52DepthBand.Unknown;
}

public static class S52Portrayal
{
    public const ushort Coastline = 30, DepthArea = 42, DepthContour = 43, LandArea = 71, Lights = 75, Sounding = 129, Wrecks = 159;
    // S-57 attribute codes: DRVAL1=87, DRVAL2=88, VALDCO=174.
    public const ushort DepthRangeMinimumAttribute = 87, DepthRangeMaximumAttribute = 88, DepthContourValueAttribute = 174;
    // SCAMIN is the minimum denominator scale at which an object should be displayed.
    public const ushort MinimumDisplayScaleAttribute = 133;

    private sealed record Palette(uint Water, uint Land, uint Coast, uint Depth, uint Contour,
        uint Danger, uint Text, uint VeryShallow, uint Shallow, uint SafetyBand, uint Deep);

    private static Palette GetPalette(S52ColorScheme scheme) => scheme switch
    {
        S52ColorScheme.Night => new(0xFF000B18u, 0xFF17130Fu, 0xFFB6A58Au, 0xFF102A42u, 0xFF41647Au, 0xFFFF765Cu, 0xFFE6D8B8u, 0xFF351B24u, 0xFF2B2530u, 0xFF183142u, 0xFF102A42u),
        S52ColorScheme.Dusk => new(0xFF243642u, 0xFF51483Au, 0xFFC3B28Fu, 0xFF29495Au, 0xFF7795A0u, 0xFFFF9A72u, 0xFFE6D8B8u, 0xFF68404Au, 0xFF4C4650u, 0xFF354D5A, 0xFF29495Au),
        _ => new(0xFFD5E8F0u, 0xFFE8D9B5u, 0xFF625D4Du, 0xFFB9D8E8u, 0xFF668FA3u, 0xFFB33B32u, 0xFF263746u, 0xFFF2C6A0u, 0xFFE5D9B8u, 0xFFC5DCE8u, 0xFFB9D8E8u)
    };

    /// <summary>Returns the water/background colour for the selected display palette.</summary>
    public static uint GetBackgroundArgb(S52ColorScheme scheme = S52ColorScheme.Day) => GetPalette(scheme).Water;

    public static S52DepthBand ClassifyDepthArea(
        FeatureObject feature, S52DisplaySettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (feature.Frid.ObjectClass != DepthArea)
            return S52DepthBand.Unknown;

        settings ??= S52DisplaySettings.Default;
        if (!TryReadDepth(feature, DepthRangeMinimumAttribute, out var minimum) ||
            !TryReadDepth(feature, DepthRangeMaximumAttribute, out var maximum) ||
            minimum > maximum)
            return S52DepthBand.Unknown;

        if (maximum <= settings.ShallowDepthMeters)
            return S52DepthBand.VeryShallow;
        if (minimum < settings.SafetyDepthMeters && maximum > settings.SafetyDepthMeters)
            return S52DepthBand.SafetyBand;
        if (maximum <= settings.SafetyDepthMeters)
            return S52DepthBand.Shallow;
        return S52DepthBand.Deep;
    }

    /// <summary>
    /// Applies the ENC feature's SCAMIN visibility threshold. The supplied scale is
    /// the chart-scale denominator (for example 50,000 for 1:50,000). Missing or
    /// malformed SCAMIN is treated as unrestricted so bad metadata never silently
    /// removes chart information; a valid SCAMIN hides the object when zoomed farther out.
    /// </summary>
    public static bool IsVisibleAtScale(FeatureObject feature, long displayScaleDenominator)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (displayScaleDenominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(displayScaleDenominator));

        var values = feature.FindAttributes(MinimumDisplayScaleAttribute).ToArray();
        if (values.Length != 1 ||
            !long.TryParse(values[0].Value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var minimumScale) ||
            minimumScale <= 0)
            return true;

        return displayScaleDenominator <= minimumScale;
    }

    public static S52FeatureStyle Resolve(
        FeatureObject feature, S52ColorScheme scheme = S52ColorScheme.Day,
        S52DisplaySettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(feature);
        settings ??= S52DisplaySettings.Default;
        var style = Resolve(feature.Frid.ObjectClass, feature.Frid.Primitive, scheme);
        if (feature.Frid.ObjectClass == DepthArea)
        {
            var palette = GetPalette(scheme);
            var band = ClassifyDepthArea(feature, settings);
            var fill = band switch
            {
                S52DepthBand.VeryShallow => palette.VeryShallow,
                S52DepthBand.Shallow => palette.Shallow,
                S52DepthBand.SafetyBand => palette.SafetyBand,
                S52DepthBand.Deep => palette.Deep,
                _ => style.FillArgb
            };
            return style with { FillArgb = fill, DepthBand = band };
        }

        if (feature.Frid.ObjectClass == DepthContour &&
            TryReadDepth(feature, DepthContourValueAttribute, out var contour) &&
            Math.Abs(contour - settings.SafetyDepthMeters) < 0.001)
        {
            var palette = GetPalette(scheme);
            return style with { LineArgb = palette.Danger, LineWidth = 2.2, DisplayPriority = 75 };
        }
        return style;
    }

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

    private static bool TryReadDepth(FeatureObject feature, ushort attributeCode, out double depth)
    {
        depth = 0;
        var values = feature.FindAttributes(attributeCode).ToArray();
        if (values.Length != 1 || string.IsNullOrWhiteSpace(values[0].Value))
            return false;
        // DRVAL1/DRVAL2 and VALDCO are signed real-valued depths. Negative
        // values are valid (for example, drying areas relative to chart datum).
        return double.TryParse(values[0].Value,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out depth) &&
            double.IsFinite(depth);
    }
}