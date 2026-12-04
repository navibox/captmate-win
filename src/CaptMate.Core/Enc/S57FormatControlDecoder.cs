using System.Globalization;
using System.Text;

namespace CaptMate.Core.Enc;

public enum S57DecodedValueKind { Text, Integer, Real }

public sealed record S57DecodedValue(S57DecodedValueKind Kind, object Value);

/// <summary>
/// Decodes a deliberately limited ASCII subset of ISO 8211 format controls.
/// Supports fixed-width A, I and R fields plus nested repetition groups.
/// Binary data types, variable-width formats and control-character-delimited
/// subfields are rejected rather than guessed.
/// </summary>
public static class S57FormatControlDecoder
{
    private const int MaximumExpandedItems = 100_000;

    public static IReadOnlyList<S57DecodedValue> Decode(
        Iso8211Field field, S57FieldDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(definition);
        if (!string.Equals(field.Tag, definition.Tag, StringComparison.Ordinal))
            throw new ArgumentException("Field tag does not match its DDR definition.", nameof(definition));

        var parser = new FormatParser(definition.FormatControls);
        var formats = parser.Parse();
        var values = new List<S57DecodedValue>(formats.Count);
        var offset = 0;
        foreach (var format in formats)
        {
            if (offset + format.Width > field.Data.Length)
                throw new Iso8211Exception($"S-57 field '{field.Tag}' is shorter than its declared format controls.");
            var bytes = field.Data.AsSpan(offset, format.Width);
            foreach (var value in bytes)
                if (value < 0x20 || value > 0x7E)
                    throw new Iso8211Exception($"S-57 field '{field.Tag}' contains non-printable or non-ASCII data.");
            var raw = Encoding.ASCII.GetString(bytes);
            offset += format.Width;
            if (raw.Any(character => character > 0x7F || character < 0x20))
                throw new Iso8211Exception($"S-57 field '{field.Tag}' contains non-printable or non-ASCII data.");
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
                throw new Iso8211Exception($"S-57 field '{field.Tag}' contains an empty {format.Code} value.");

            switch (format.Code)
            {
                case 'A':
                    values.Add(new S57DecodedValue(S57DecodedValueKind.Text, raw.TrimEnd()));
                    break;
                case 'I':
                    if (!long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                        throw new Iso8211Exception($"S-57 field '{field.Tag}' contains an invalid integer value '{trimmed}'.");
                    values.Add(new S57DecodedValue(S57DecodedValueKind.Integer, integer));
                    break;
                case 'R':
                    if (!decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var real))
                        throw new Iso8211Exception($"S-57 field '{field.Tag}' contains an invalid real value '{trimmed}'.");
                    values.Add(new S57DecodedValue(S57DecodedValueKind.Real, real));
                    break;
                default:
                    throw new Iso8211Exception($"S-57 format code '{format.Code}' is not supported.");
            }
        }

        if (offset != field.Data.Length)
            throw new Iso8211Exception($"S-57 field '{field.Tag}' has {field.Data.Length - offset} trailing byte(s) beyond its declared format.");
        return values;
    }

    private sealed record FormatItem(char Code, int Width);

    private sealed class FormatParser
    {
        private readonly string _text;
        private int _position;
        private readonly List<FormatItem> _items = [];

        public FormatParser(string text) => _text = text ?? throw new ArgumentNullException(nameof(text));

        public IReadOnlyList<FormatItem> Parse()
        {
            SkipWhitespace();
            if (!Consume('(')) throw Error("Format controls must begin with '('");
            ParseSequence(')');
            SkipWhitespace();
            if (_position != _text.Length) throw Error("Unexpected trailing format-control content");
            if (_items.Count == 0) throw Error("Format controls contain no data items");
            return _items;
        }

        private void ParseSequence(char terminator)
        {
            while (true)
            {
                SkipWhitespace();
                if (Consume(terminator)) return;
                if (_position >= _text.Length) throw Error("Unterminated format-control group");

                var repeat = ReadOptionalNumber();
                SkipWhitespace();
                if (Consume('('))
                {
                    var start = _items.Count;
                    ParseSequence(')');
                    var group = _items.Skip(start).ToArray();
                    if (group.Length == 0) throw Error("Repeated format group cannot be empty");
                    _items.RemoveRange(start, _items.Count - start);
                    AddRepeated(group, repeat ?? 1);
                }
                else
                {
                    if (repeat is not null) throw Error("A repetition count must be followed by a parenthesized group");
                    if (_position >= _text.Length) throw Error("Missing format code");
                    var code = char.ToUpperInvariant(_text[_position++]);
                    if (code is not ('A' or 'I' or 'R'))
                        throw Error($"Format code '{code}' is unsupported; only A, I and R are supported");
                    SkipWhitespace();
                    if (!Consume('(')) throw Error("A fixed-width format code must include a width");
                    var width = ReadRequiredNumber();
                    SkipWhitespace();
                    if (Consume('.'))
                    {
                        _ = ReadRequiredNumber(); // Decimal precision is metadata; the encoded value includes its own decimal point.
                        SkipWhitespace();
                    }
                    if (!Consume(')')) throw Error("Format width is missing ')'");
                    if (width <= 0) throw Error("Format width must be positive");
                    AddRepeated([new FormatItem(code, width)], 1);
                }

                SkipWhitespace();
                if (Consume(',')) continue;
                if (Peek() == terminator) continue;
                throw Error("Expected ',' or group terminator");
            }
        }

        private void AddRepeated(IReadOnlyList<FormatItem> group, int repeat)
        {
            if (repeat <= 0 || (long)_items.Count + (long)group.Count * repeat > MaximumExpandedItems)
                throw Error("Format repetition exceeds the supported limit");
            for (var i = 0; i < repeat; i++) _items.AddRange(group);
        }

        private int? ReadOptionalNumber()
        {
            SkipWhitespace();
            var start = _position;
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position])) _position++;
            return start == _position ? null :
                int.TryParse(_text.AsSpan(start, _position - start), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var value) ? value : throw Error("Invalid repetition count");
        }

        private int ReadRequiredNumber() =>
            ReadOptionalNumber() ?? throw Error("Expected a numeric width or precision");

        private char Peek() => _position < _text.Length ? _text[_position] : '\0';
        private bool Consume(char value)
        {
            if (Peek() != value) return false;
            _position++;
            return true;
        }
        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position])) _position++;
        }
        private Iso8211Exception Error(string message) =>
            new($"Invalid S-57 format controls '{_text}' at offset {_position}: {message}.");
    }
}
