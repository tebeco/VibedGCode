using System.Text.RegularExpressions;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using GCode.Language;

namespace GCode.Editor.Features.Editing;

public sealed partial class GCodeColorizer : DocumentColorizingTransformer
{
    public bool IsXml { get; set; }
    public IBrush GCommand { get; set; } = Brushes.LightBlue;
    public IBrush MCommand { get; set; } = Brushes.Plum;
    public IBrush Parameter { get; set; } = Brushes.Turquoise;
    public IBrush Number { get; set; } = Brushes.Wheat;
    public IBrush Comment { get; set; } = Brushes.Gray;
    public IBrush Error { get; set; } = Brushes.Salmon;

    public IReadOnlyDictionary<int, CodeDiagnostic> Problems { get; set; } = new Dictionary<int, CodeDiagnostic>();

    private IBrush WordBrush(char letter) => char.ToUpperInvariant(letter) switch
    {
        'G' => GCommand,
        'M' => MCommand,
        _ => Parameter
    };

    // Keep unfinished commands and comments highlighted while the user types.
    [GeneratedRegex(@";.*|\([^)]*\)?|%|[GgMm]\s*[+-]?[0-9]*\.?[0-9]*|[A-Za-z]|[0-9.+-]+")]
    private static partial Regex Tokens();

    [GeneratedRegex(@"<!--.*?(?:-->|$)|""[^""]*""?|'[^']*'?|<[/?]?[\w:.-]*|[/?]?>|[\w:.-]+")]
    private static partial Regex XmlTokens();

    private IBrush XmlBrush(ReadOnlySpan<char> token) => token switch
    {
        ['<', '!', ..] => Comment,
        ['"' or '\'', ..] => Number,
        ['<' or '>' or '/' or '?', ..] => GCommand,
        _ => Parameter
    };

    protected override void ColorizeLine(DocumentLine line)
    {
        string text = CurrentContext.Document.GetText(line);
        var tokens = IsXml ? XmlTokens() : Tokens();
        foreach (var token in tokens.EnumerateMatches(text))
        {
            char first = text[token.Index];
            var brush = IsXml ? XmlBrush(text.AsSpan(token.Index, token.Length))
                : first is ';' or '(' or '%' ? Comment
                : char.IsAsciiLetter(first) ? WordBrush(first) : Number;
            int start = line.Offset + token.Index;
            ChangeLinePart(start, start + token.Length,
                element => element.TextRunProperties.SetForegroundBrush(brush));
        }

        if (Problems.TryGetValue(line.LineNumber - 1, out var diagnostic)
            && diagnostic.Length > 0 && diagnostic.Column + diagnostic.Length <= line.Length)
        {
            int start = line.Offset + diagnostic.Column;
            ChangeLinePart(start, start + diagnostic.Length, element =>
            {
                element.TextRunProperties.SetForegroundBrush(Error);
                element.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
            });
        }
    }
}
