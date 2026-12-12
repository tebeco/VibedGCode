using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.Input;
using GCode.Editor.Features.Completion;
using GCode.Editor.Features.Diagnostics;
using GCode.Editor.Features.Documents;
using GCode.Editor.Features.Editing;
using GCode.Editor.Features.Explorer;
using GCode.Editor.Features.Inspection;
using GCode.Editor.Features.Machine;
using GCode.Simulation;

namespace GCode.Editor;

public sealed partial class WorkspaceViewModel
{
    private static string Sample(CutterKind kind)
    {
        string file = $"{kind.ToString().ToLowerInvariant()}.gcode";
        using var reader = new StreamReader(typeof(WorkspaceViewModel).Assembly.GetManifestResourceStream(file)!);
        return reader.ReadToEnd().TrimEnd();
    }

    public TextDocument Document { get; } = new(Sample(CutterKind.Drill));
    public DocumentViewModel Files { get; }
    public EditingViewModel Editing { get; }
    public InspectorViewModel Inspector { get; } = new();
    public CompletionViewModel Completion { get; }
    public ProblemsViewModel Problems { get; }
    public MachineViewModel Machine { get; }
    public ExplorerViewModel Explorer { get; }

    public WorkspaceViewModel(IDocumentDialogs dialogs, Func<Task<string?>> pickStock, StockModel? initialModel = null,
        GCodeProject? initialProject = null)
    {
        Machine = new(Document, pickStock, initialModel);
        Files = new(Document, dialogs);
        Editing = new(Document);
        Completion = new(Document, Editing);
        Problems = new(Document, Editing);
        Explorer = new(Files, Machine);
        Explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Explorer.IsXml))
            {
                Problems.IsXml = Explorer.IsXml;
                ConfigureEditor();
            }
        };
        Files.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Files.IsReadOnly)) ConfigureEditor();
        };
        void ConfigureEditor()
        {
            Completion.Dismiss();
            Completion.IsEnabled = !Files.IsReadOnly && !Explorer.IsXml;
        }
        Editing.CursorChanged += () =>
        {
            Completion.Dismiss();
            Inspector.Inspect(Explorer.IsXml ? "" : Editing.CurrentLine);
        };
        if (initialProject is null)
            Editing.UpdateCursor(Document.GetLineByNumber(2).EndOffset);
        else
            Explorer.Start(initialProject);
    }

    [RelayCommand]
    private async Task LoadExampleAsync(CutterKind kind)
    {
        if (Machine.IsPlaying) Machine.PlayCommand.Execute(null);
        if (!await Files.LoadExampleAsync(Sample(kind))) return;
        if (kind == CutterKind.Turn)
            Machine.Definition = MachineDefinition.VerticalTurn;
        else if (kind == CutterKind.Mill)
            Machine.Definition = MachineDefinition.VerticalMill;
        Machine.Kind = kind;
        Machine.RewindCommand.Execute(null);
        Editing.Select(Document.GetLineByNumber(2).EndOffset);
    }
}
