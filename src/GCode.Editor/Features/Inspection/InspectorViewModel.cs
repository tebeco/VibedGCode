using CommunityToolkit.Mvvm.ComponentModel;
using GCode.Language;

namespace GCode.Editor.Features.Inspection;

public sealed record InspectedWord(GCodeWord Word)
{
    public string Token => Word.ToString();
    public string Description => GCodeLanguage.Describe(Word) ?? "Numeric word";
    public bool IsG => Word.Letter == 'G';
    public bool IsM => Word.Letter == 'M';
}

public sealed partial class InspectorViewModel : ObservableObject
{
    private string? _previousLine;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<InspectedWord> Words { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string? Error { get; private set; }

    public bool IsEmpty => Words.Count == 0 && Error is null;

    public void Inspect(string line)
    {
        if (_previousLine == line)
            return;

        _previousLine = line;
        try
        {
            var block = GCodeParser.Parse(line).FirstOrDefault();
            Words = block?.Words.Select(word => new InspectedWord(word)).ToArray() ?? [];
            Error = null;
        }
        catch (GCodeParseException error)
        {
            Words = [];
            Error = error.Reason;
        }
    }
}
