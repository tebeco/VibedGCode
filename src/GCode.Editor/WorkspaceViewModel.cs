using AvaloniaEdit.Document;
using GCode.Editor.Features.Completion;
using GCode.Editor.Features.Diagnostics;
using GCode.Editor.Features.Documents;
using GCode.Editor.Features.Editing;
using GCode.Editor.Features.Inspection;

namespace GCode.Editor;

public sealed class WorkspaceViewModel
{
    private const string Sample = """
        G90
        G0 X10 Y5
        G0 X1 Y2
        """;

    public TextDocument Document { get; } = new(Sample);
    public DocumentViewModel Files { get; }
    public EditingViewModel Editing { get; }
    public InspectorViewModel Inspector { get; } = new();
    public CompletionViewModel Completion { get; }
    public ProblemsViewModel Problems { get; }

    public WorkspaceViewModel(IDocumentDialogs dialogs)
    {
        Files = new(Document, dialogs);
        Editing = new(Document);
        Completion = new(Document, Editing);
        Problems = new(Document, Editing);
        Editing.CursorChanged += () =>
        {
            Completion.Dismiss();
            Inspector.Inspect(Editing.CurrentLine);
        };
        Editing.UpdateCursor(Document.GetLineByNumber(2).EndOffset);
    }
}
