namespace GCode;

/// <summary>A syntax error with its location in the original G-code.</summary>
public sealed class GCodeParseException : FormatException
{
    internal GCodeParseException(int lineNumber, int column, string message)
        : base($"Line {lineNumber}, column {column}: {message}")
    {
        LineNumber = lineNumber;
        Column = column;
        Reason = message;
    }

    /// <summary>One-based source line number.</summary>
    public int LineNumber { get; }

    /// <summary>One-based source column.</summary>
    public int Column { get; }

    /// <summary>The error description without the source location.</summary>
    public string Reason { get; }
}
