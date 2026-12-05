namespace CaptMate.Core.Mooring;

/// <summary>Physical berth equipment recorded as reference data, not as a surveyed measurement.</summary>
public enum BerthFixtureType
{
    Fender = 1,
    Bollard = 2
}

/// <summary>
/// A mapped berth fixture. Ratings are optional because catalogue data may be
/// unavailable; unknown ratings must never be inferred from fixture type.
/// </summary>
public sealed record BerthFixture(
    string Id,
    string Name,
    BerthFixtureType Type,
    GeoPosition Position,
    double? SafeWorkingLoadTonnes = null,
    double? EnergyAbsorptionKiloJoules = null,
    double? ReactionForceKiloNewtons = null)
{
    public string DisplayLabel => Type switch
    {
        BerthFixtureType.Bollard => SafeWorkingLoadTonnes is double swl
            ? $"{Name} · Bollard · SWL {swl:0.##} t"
            : $"{Name} · Bollard · SWL unknown",
        BerthFixtureType.Fender => EnergyAbsorptionKiloJoules is double energy
            ? $"{Name} · Fender · {energy:0.##} kJ"
            : $"{Name} · Fender · rating unknown",
        _ => Name
    };
}
