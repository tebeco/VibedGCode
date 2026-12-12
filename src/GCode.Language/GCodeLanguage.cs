using System.Globalization;

namespace GCode.Language;

/// <summary>A syntax error with a zero-based line and UTF-16 range.</summary>
public sealed record CodeDiagnostic(int Line, int Column, int Length, string Message)
{
    /// <summary>A one-based source location for display.</summary>
    public string Location => $"Line {Line + 1}, column {Column + 1}";
}

/// <summary>A suggestion replacing a zero-based UTF-16 range on the current line.</summary>
public sealed record CodeCompletion(string Label, string Detail, string InsertText, int Start, int Length);

/// <summary>Shared G-code editing features for the desktop editor and language server.</summary>
public static class GCodeLanguage
{
    private static readonly (string Label, string Detail)[] Vocabulary =
    [
        ("G0", "Rapid positioning"),
        ("G1", "Linear interpolation"),
        ("G2", "Clockwise arc"),
        ("G3", "Counterclockwise arc"),
        ("G4", "Dwell"),
        ("G17", "Select XY plane"),
        ("G18", "Select XZ plane"),
        ("G19", "Select YZ plane"),
        ("G20", "Use inches"),
        ("G21", "Use millimeters"),
        ("G28", "Return to home position"),
        ("G38.2", "Probe toward the workpiece"),
        ("G53", "Use machine coordinates"),
        ("G54", "Select work coordinate system 1"),
        ("G55", "Select work coordinate system 2"),
        ("G56", "Select work coordinate system 3"),
        ("G57", "Select work coordinate system 4"),
        ("G58", "Select work coordinate system 5"),
        ("G59", "Select work coordinate system 6"),
        ("G80", "Cancel canned cycle"),
        ("G81", "Drill and retract"),
        ("G90", "Absolute positioning"),
        ("G91", "Incremental positioning"),
        ("G92", "Set position offset"),
        ("G94", "Feed per minute"),
        ("G98", "Return to initial plane"),
        ("G99", "Return to R plane"),
        ("M0", "Program stop"),
        ("M1", "Optional stop"),
        ("M2", "End program"),
        ("M3", "Spindle clockwise"),
        ("M4", "Spindle counterclockwise"),
        ("M5", "Stop spindle"),
        ("M6", "Change tool"),
        ("M7", "Mist coolant on"),
        ("M8", "Flood coolant on"),
        ("M9", "Coolant off"),
        ("M30", "End program and reset"),
        ("X", "X coordinate"), ("Y", "Y coordinate"), ("Z", "Z coordinate"),
        ("F", "Feed rate"), ("S", "Spindle speed"), ("T", "Tool number"),
        ("I", "Arc center X"), ("J", "Arc center Y"), ("K", "Arc center Z"),
        ("R", "Retract plane or arc radius"), ("P", "Dwell time or parameter"),
        ("L", "Cycle repeat count"),
        ("E", "Extrusion distance"), ("N", "Block number"),
    ];

    /// <summary>Returns the completion description for a word, or null for an unknown word.</summary>
    public static string? Describe(GCodeWord word)
    {
        char letter = char.ToUpperInvariant(word.Letter);
        string label = letter is 'G' or 'M'
            ? string.Create(CultureInfo.InvariantCulture, $"{letter}{word.Value:G29}")
            : letter.ToString();
        return Vocabulary.FirstOrDefault(entry => entry.Label == label).Detail;
    }

    /// <summary>Reports the first syntax error on each invalid line, continuing after errors.</summary>
    public static IReadOnlyList<CodeDiagnostic> Diagnose(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var diagnostics = new List<CodeDiagnostic>();
        int lineNumber = 0;
        foreach (var span in text.AsSpan().EnumerateLines())
        {
            string line = span.ToString();
            try
            {
                GCodeParser.Parse(line);
            }
            catch (GCodeParseException error)
            {
                int column = error.Column - 1;
                int length = char.IsSurrogatePair(line, column) ? 2 : 1;
                diagnostics.Add(new(lineNumber, column, length, error.Reason));
            }

            lineNumber++;
        }

        return diagnostics;
    }

    /// <summary>Completes the word at a zero-based UTF-16 caret column on a single line.</summary>
    public static IReadOnlyList<CodeCompletion> Complete(string line, int column)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, line.Length);
        if (InComment(line.AsSpan(0, column)))
            return [];

        int start = column;
        while (start > 0 && IsNumberPart(line[start - 1]))
            start--;
        if (start > 0 && char.IsAsciiLetter(line[start - 1]))
            start--;

        int end = column;
        if (start == column && end < line.Length && char.IsAsciiLetter(line[end]))
            end++;
        var prefix = line.AsSpan(start, end - start);

        // Replace the entire command, but never consume a coordinate's numeric value.
        bool command = !prefix.IsEmpty && char.ToUpperInvariant(prefix[0]) is 'G' or 'M';
        bool afterValue = !command && column == line.Length && prefix.Length > 1
            && char.IsAsciiLetter(prefix[0]) && char.IsAsciiDigit(prefix[^1]);
        if (command)
        {
            while (end < line.Length && IsNumberPart(line[end]))
                end++;
        }
        else if (afterValue)
        {
            // Explicit completion after e.g. X10 offers the next word, separated by a space.
            prefix = [];
            start = column;
        }

        var matches = new List<CodeCompletion>();
        foreach (var (label, detail) in Vocabulary)
        {
            if (label.AsSpan().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                matches.Add(new(label, detail, afterValue ? " " + label : label, start, end - start));
        }

        if (!prefix.IsEmpty || start == 0)
            return matches;

        // Suggest relevant parameters first, keeping other dialects' words available.
        try
        {
            var block = GCodeParser.Parse(line[..start]).FirstOrDefault();
            string preferred = block?['G'] switch
            {
                0 => "XYZ",
                1 => "XYZFE",
                2 or 3 => "XYZFIJKR",
                4 => "P",
                81 => "XYZRFL",
                _ when block?['M'] is 3 or 4 => "S",
                _ when block?['M'] is 6 => "T",
                _ => "GM",
            };
            return matches.OrderByDescending(item =>
                preferred.Contains(item.Label[0]) && block?[item.Label[0]] is null).ToArray();
        }
        catch (GCodeParseException)
        {
            return matches;
        }
    }

    private static bool IsNumberPart(char c) => char.IsAsciiDigit(c) || c is '+' or '-' or '.';

    private static bool InComment(ReadOnlySpan<char> beforeCaret)
    {
        bool parenthesized = false;
        foreach (char c in beforeCaret)
        {
            if (c == '(')
                parenthesized = true;
            else if (c == ')')
                parenthesized = false;
            else if (c == ';' && !parenthesized)
                return true;
        }

        return parenthesized;
    }
}
