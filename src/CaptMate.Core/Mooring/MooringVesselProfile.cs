namespace CaptMate.Core.Mooring;

/// <summary>Named vessel dimensions and GNSS antenna offsets for mooring calculations.</summary>
public sealed record MooringVesselProfile(
    string Id,
    string Name,
    double LengthMetres,
    double BeamMetres,
    double AntennaForwardOfCentreMetres,
    double AntennaStarboardOfCentreMetres)
{
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
            errors.Add("Vessel profile ID is required.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > 80)
            errors.Add("Vessel profile name is required and cannot exceed 80 characters.");
        if (!double.IsFinite(LengthMetres) || LengthMetres is <= 0 or > 1000)
            errors.Add("Vessel length must be finite and within 0..1000 metres.");
        if (!double.IsFinite(BeamMetres) || BeamMetres is <= 0 or > 200)
            errors.Add("Vessel beam must be finite and within 0..200 metres.");
        if (!double.IsFinite(AntennaForwardOfCentreMetres) ||
            Math.Abs(AntennaForwardOfCentreMetres) > 1000)
            errors.Add("GNSS forward offset must be finite and within ±1000 metres.");
        if (!double.IsFinite(AntennaStarboardOfCentreMetres) ||
            Math.Abs(AntennaStarboardOfCentreMetres) > 200)
            errors.Add("GNSS starboard offset must be finite and within ±200 metres.");
        return errors;
    }

    public VesselGeometry ToGeometry()
    {
        var errors = Validate();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(MooringVesselProfile));
        return new VesselGeometry(LengthMetres, BeamMetres,
            AntennaForwardOfCentreMetres, AntennaStarboardOfCentreMetres);
    }
}
