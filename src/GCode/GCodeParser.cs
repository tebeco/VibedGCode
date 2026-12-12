using System.Globalization;

namespace GCode;

/// <summary>Parses numeric G-code words without interpreting machine state.</summary>
public static class GCodeParser
{
    /// <summary>Reads G-code in source order, skipping comments, empty lines and standalone % markers.</summary>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="GCodeParseException">A word or comment is malformed.</exception>
    public static GCodeProgram Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var blocks = new List<GCodeBlock>();
        int lineNumber = 0;
        foreach (var line in source.AsSpan().EnumerateLines())
        {
            lineNumber++;
            if (line.Trim().SequenceEqual("%"))
                continue;

            var words = new List<GCodeWord>();
            int position = 0;
            while (position < line.Length)
            {
                char current = line[position];
                if (current == ';')
                    break;

                if (char.IsWhiteSpace(current))
                    position++;
                else if (current == '(')
                    position = SkipComment(line, position, lineNumber);
                else if (char.IsAsciiLetter(current))
                    words.Add(ReadWord(line, ref position, lineNumber));
                else
                {
                    int length = position + 1 < line.Length && char.IsSurrogatePair(current, line[position + 1]) ? 2 : 1;
                    throw new GCodeParseException(lineNumber, position + 1, $"Unexpected character '{line.Slice(position, length)}'.");
                }
            }

            if (words.Count > 0)
                blocks.Add(new GCodeBlock(lineNumber, words));
        }

        return new GCodeProgram(blocks);
    }

    private static int SkipComment(ReadOnlySpan<char> line, int start, int lineNumber)
    {
        int offset = line[(start + 1)..].IndexOfAny('(', ')');
        if (offset < 0)
            throw new GCodeParseException(lineNumber, start + 1, "Unclosed comment.");

        int end = start + 1 + offset;
        if (line[end] == '(')
            throw new GCodeParseException(lineNumber, end + 1, "Nested comments are unsupported.");

        return end + 1;
    }

    private static GCodeWord ReadWord(ReadOnlySpan<char> line, ref int position, int lineNumber)
    {
        int column = position + 1;
        char letter = char.ToUpperInvariant(line[position++]);
        while (position < line.Length && char.IsWhiteSpace(line[position]))
            position++;

        // Stop at the next letter, including E in compact inputs such as X1E2.
        int start = position;
        if (position < line.Length && line[position] is '+' or '-')
            position++;

        while (position < line.Length && char.IsAsciiDigit(line[position]))
            position++;

        if (position < line.Length && line[position] == '.')
        {
            position++;
            while (position < line.Length && char.IsAsciiDigit(line[position]))
                position++;
        }

        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(line[start..position], styles, CultureInfo.InvariantCulture, out var value))
            throw new GCodeParseException(lineNumber, column, $"Expected a decimal value for {letter}.");

        return new GCodeWord(letter, value);
    }
}
