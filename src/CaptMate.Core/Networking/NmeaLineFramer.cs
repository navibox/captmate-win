using System.Text;

namespace CaptMate.Core.Networking;

/// <summary>
/// Converts a byte stream into complete NMEA lines. Handles CRLF, LF, and
/// sentences split across TCP reads. It never silently truncates long lines.
/// </summary>
public sealed class NmeaLineFramer
{
    public const int DefaultMaximumLineLength = 1024;

    private readonly int _maximumLineLength;
    private readonly List<byte> _pending = [];

    public NmeaLineFramer(int maximumLineLength = DefaultMaximumLineLength)
    {
        if (maximumLineLength < 16)
            throw new ArgumentOutOfRangeException(nameof(maximumLineLength));

        _maximumLineLength = maximumLineLength;
    }

    public IReadOnlyList<string> Feed(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string>();
        foreach (var value in bytes)
        {
            if (value == (byte)'\\n')
            {
                AddPendingLine(lines);
                continue;
            }

            if (value > 0x7F)
                throw new InvalidDataException("NMEA network data must be ASCII.");

            if (_pending.Count >= _maximumLineLength)
                throw new InvalidDataException($"NMEA line exceeds {_maximumLineLength} bytes.");

            _pending.Add(value);
        }

        return lines;
    }

    /// <summary>Emits a final unterminated line, useful at the end of a UDP datagram.</summary>
    public IReadOnlyList<string> CompletePendingLine()
    {
        var lines = new List<string>();
        AddPendingLine(lines);
        return lines;
    }

    private void AddPendingLine(List<string> lines)
    {
        if (_pending.Count > 0 && _pending[^1] == (byte)'\\r')
            _pending.RemoveAt(_pending.Count - 1);

        if (_pending.Count > 0)
            lines.Add(Encoding.ASCII.GetString(_pending.ToArray()));

        _pending.Clear();
    }
}
