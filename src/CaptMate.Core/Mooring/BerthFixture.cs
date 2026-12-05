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
    double? ReactionForceKiloNewtons = null);
