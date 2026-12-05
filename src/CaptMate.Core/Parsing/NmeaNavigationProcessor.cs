using System.Globalization;
using CaptMate.Core.Models;
using CaptMate.Core.Geo;

namespace CaptMate.Core.Parsing;

/// <summary>
/// Converts common NMEA 0183 navigation sentences into a quality-tagged
/// vessel snapshot. Invalid checksums are never used for navigation state.
/// </summary>
public sealed class NmeaNavigationProcessor
{
    private readonly object _gate = new();
    private VesselState _state = new();

    public VesselState Snapshot
    {
        get { lock (_gate) return _state; }
    }

    public NmeaNavigationObservation Process(NmeaSentence sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        if (sentence.ChecksumStatus == NmeaChecksumStatus.Invalid)
            return new NmeaNavigationObservation(false, "Sentence checksum is invalid.", Snapshot);

        var quality = sentence.ChecksumStatus == NmeaChecksumStatus.Valid
            ? DataQuality.Valid : DataQuality.Estimated;

        lock (_gate)
        {
            try
            {
                switch (sentence.Formatter)
                {
                    case "RMC":
                        ProcessRmc(sentence, quality);
                        break;
                    case "GGA":
                        ProcessGga(sentence, quality);
                        break;
                    case "VTG":
                        ProcessVtg(sentence, quality);
                        break;
                    case "HDT":
                        ProcessHdt(sentence, quality);
                        break;
                    case "ROT":
                        ProcessRot(sentence, quality);
                        break;
                    default:
                        return new NmeaNavigationObservation(false,
                            $"Formatter '{sentence.Formatter}' does not update vessel navigation state.", _state);
                }

                return new NmeaNavigationObservation(true, null, _state);
            }
            catch (FormatException exception)
            {
                return new NmeaNavigationObservation(false, exception.Message, _state);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                return new NmeaNavigationObservation(false, exception.Message, _state);
            }
        }
    }

    private void ProcessRmc(NmeaSentence sentence, DataQuality quality)
    {
        RequireFields(sentence, 9);
        if (!string.Equals(sentence.Fields[1], "A", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("RMC status is not active; position and motion values were not updated.");

        var position = ParsePosition(sentence.Fields[2], sentence.Fields[3],
            sentence.Fields[4], sentence.Fields[5]);
        _state = _state with
        {
            LatitudeDegrees = Value(position.LatitudeDegrees, sentence, quality),
            LongitudeDegrees = Value(position.LongitudeDegrees, sentence, quality),
            SpeedOverGroundKnots = ParseOptional(sentence.Fields[6], sentence, quality) ?? _state.SpeedOverGroundKnots,
            CourseOverGroundDegrees = ParseBearing(sentence.Fields[7], sentence, quality) ?? _state.CourseOverGroundDegrees
        };
    }

    private void ProcessGga(NmeaSentence sentence, DataQuality quality)
    {
        RequireFields(sentence, 9);
        if (!int.TryParse(sentence.Fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var fixQuality) ||
            fixQuality <= 0)
            throw new FormatException("GGA fix quality indicates no valid position fix.");

        var position = ParsePosition(sentence.Fields[1], sentence.Fields[2],
            sentence.Fields[3], sentence.Fields[4]);
        _state = _state with
        {
            LatitudeDegrees = Value(position.LatitudeDegrees, sentence, quality),
            LongitudeDegrees = Value(position.LongitudeDegrees, sentence, quality)
        };
    }

    private void ProcessVtg(NmeaSentence sentence, DataQuality quality)
    {
        RequireFields(sentence, 8);
        _state = _state with
        {
            CourseOverGroundDegrees = ParseBearing(sentence.Fields[0], sentence, quality) ?? _state.CourseOverGroundDegrees,
            SpeedOverGroundKnots = ParseOptional(sentence.Fields[4], sentence, quality) ?? _state.SpeedOverGroundKnots
        };
    }

    private void ProcessHdt(NmeaSentence sentence, DataQuality quality)
    {
        RequireFields(sentence, 2);
        if (!string.Equals(sentence.Fields[1], "T", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("HDT heading reference must be true (T).");
        _state = _state with { HeadingTrueDegrees = ParseBearing(sentence.Fields[0], sentence, quality) ?? _state.HeadingTrueDegrees };
    }

    private void ProcessRot(NmeaSentence sentence, DataQuality quality)
    {
        RequireFields(sentence, 1);
        if (sentence.Fields.Count > 1 &&
            !string.Equals(sentence.Fields[1], "A", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("ROT status is not valid.");
        var value = ParseSignedOptional(sentence.Fields[0], sentence, quality);
        if (value is null)
            throw new FormatException("ROT value is empty or invalid.");
        _state = _state with { RateOfTurnDegreesPerMinute = value };
    }

    private static void RequireFields(NmeaSentence sentence, int count)
    {
        if (sentence.Fields.Count < count)
            throw new FormatException($"{sentence.Formatter} sentence has fewer than {count} required fields.");
    }

    private static GeoPosition ParsePosition(string latitude, string northSouth, string longitude, string eastWest)
    {
        var lat = ParseDegreesMinutes(latitude, 2);
        var lon = ParseDegreesMinutes(longitude, 3);
        if (northSouth is "S") lat = -lat;
        else if (northSouth is not "N") throw new FormatException("Latitude hemisphere must be N or S.");
        if (eastWest is "W") lon = -lon;
        else if (eastWest is not "E") throw new FormatException("Longitude hemisphere must be E or W.");
        try { return new GeoPosition(lat, lon); }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new FormatException("NMEA position is outside geographic limits.", exception);
        }
    }

    private static double ParseDegreesMinutes(string text, int degreeDigits)
    {
        if (string.IsNullOrWhiteSpace(text) ||
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new FormatException("NMEA coordinate is empty or invalid.");

        var degrees = Math.Floor(value / 100);
        var minutes = value - degrees * 100;
        if (minutes is < 0 or >= 60 || degrees > (degreeDigits == 2 ? 90 : 180) ||
            (degrees == (degreeDigits == 2 ? 90 : 180) && minutes > 0))
            throw new FormatException("NMEA degrees/minutes coordinate is outside valid limits.");
        return degrees + minutes / 60.0;
    }

    private static DataValue<double>? ParseOptional(string text, NmeaSentence sentence, DataQuality quality)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value) || value < 0)
            throw new FormatException("NMEA numeric value is invalid.");
        return Value(value, sentence, quality);
    }

    private static DataValue<double>? ParseSignedOptional(string text, NmeaSentence sentence, DataQuality quality)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new FormatException("NMEA numeric value is invalid.");
        return Value(value, sentence, quality);
    }

    private static DataValue<double>? ParseBearing(string text, NmeaSentence sentence, DataQuality quality)
    {
        var value = ParseOptional(text, sentence, quality);
        if (value is null) return null;
        if (value.Value > 360)
            throw new FormatException("NMEA bearing must be within 0..360 degrees.");
        return value with { Value = NavigationMath.NormalizeBearing(value.Value) };
    }

    private static DataValue<double> Value(double value, NmeaSentence sentence, DataQuality quality) =>
        new(value, sentence.ReceivedAt, sentence.SourceId, quality);
}

public sealed record NmeaNavigationObservation(
    bool Accepted,
    string? Error,
    VesselState State);
