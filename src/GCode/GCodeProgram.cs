using System.Collections.ObjectModel;
using System.Globalization;

namespace GCode;

/// <summary>Read-only blocks in source order. Filters match only explicitly written codes.</summary>
public sealed class GCodeProgram : ReadOnlyCollection<GCodeBlock>
{
    internal GCodeProgram(List<GCodeBlock> blocks) : base(blocks) { }

    /// <summary>Finds blocks containing the given G code, for example G0 or G38.2.</summary>
    public IEnumerable<GCodeBlock> G(decimal code) => this.Where(block => block.HasCode('G', code));

    /// <summary>Finds blocks containing the given M code.</summary>
    public IEnumerable<GCodeBlock> M(decimal code) => this.Where(block => block.HasCode('M', code));
}

/// <summary>All the words on one line, including any repeated letters.</summary>
public sealed class GCodeBlock
{
    internal GCodeBlock(int lineNumber, List<GCodeWord> words)
    {
        LineNumber = lineNumber;
        Words = words.AsReadOnly();
    }

    /// <summary>One-based source line number, independent of any N word.</summary>
    public int LineNumber { get; }

    /// <summary>The words in the order they were written.</summary>
    public IReadOnlyList<GCodeWord> Words { get; }

    /// <summary>Tests all words for a case-insensitive letter and numeric value match.</summary>
    public bool HasCode(char letter, decimal value) =>
        Words.Contains(new GCodeWord(char.ToUpperInvariant(letter), value));

    /// <summary>Gets the last value for a letter, ignoring case, or null if absent.</summary>
    public decimal? this[char letter]
    {
        get
        {
            letter = char.ToUpperInvariant(letter);
            for (int i = Words.Count - 1; i >= 0; i--)
            {
                if (Words[i].Letter == letter)
                    return Words[i].Value;
            }

            return null;
        }
    }

    /// <summary>The X value written on this line, if present.</summary>
    public decimal? X => this['X'];

    /// <summary>The Y value written on this line, if present.</summary>
    public decimal? Y => this['Y'];

    /// <summary>The Z value written on this line, if present.</summary>
    public decimal? Z => this['Z'];

    /// <summary>Formats the words with a single space between them.</summary>
    public override string ToString() => string.Join(' ', Words);
}

/// <summary>A letter and its numeric value, such as G90 or X-1.25.</summary>
public readonly record struct GCodeWord(char Letter, decimal Value)
{
    /// <summary>Formats the word with an invariant decimal point.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Letter}{Value}");
}
