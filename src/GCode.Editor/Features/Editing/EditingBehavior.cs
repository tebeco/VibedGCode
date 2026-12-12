using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Xaml.Interactivity;
using AvaloniaEdit;
using GCode.Editor.Features.Documents;

namespace GCode.Editor.Features.Editing;

/// <summary>Bridges the AvaloniaEdit caret, text rendering and focus APIs to the workspace.</summary>
public sealed class EditingBehavior : Behavior<TextEditor>
{
    public GCodeColorizer Colorizer { get; set; } = null!;
    private WorkspaceViewModel _workspace = null!;
    private Window _window = null!;

    protected override void OnAttachedToVisualTree()
    {
        var editor = AssociatedObject!;
        _workspace = (WorkspaceViewModel)editor.DataContext!;
        var area = editor.TextArea;
        area.TextView.LineTransformers.Add(Colorizer);
        editor.CaretOffset = _workspace.Editing.Offset;
        area.Caret.PositionChanged += CaretMoved;
        _workspace.Editing.SelectionRequested += Select;
        _workspace.Problems.PropertyChanged += MarkProblems;
        _workspace.Files.PropertyChanged += RestoreFocus;
        _window = (Window)TopLevel.GetTopLevel(editor)!;
        _window.Opened += FocusEditor;
    }

    protected override void OnDetachedFromVisualTree()
    {
        var area = AssociatedObject!.TextArea;
        area.TextView.LineTransformers.Remove(Colorizer);
        area.Caret.PositionChanged -= CaretMoved;
        _workspace.Editing.SelectionRequested -= Select;
        _workspace.Problems.PropertyChanged -= MarkProblems;
        _workspace.Files.PropertyChanged -= RestoreFocus;
        _window.Opened -= FocusEditor;
    }

    private void FocusEditor(object? sender, EventArgs e) => AssociatedObject!.TextArea.Focus();

    private void CaretMoved(object? sender, EventArgs e) =>
        _workspace.Editing.UpdateCursor(AssociatedObject!.CaretOffset);

    private void MarkProblems(object? sender, PropertyChangedEventArgs e)
    {
        var errors = _workspace.Problems.Items;
        if (errors.Count == 0 && Colorizer.Problems.Count == 0)
            return;

        Colorizer.Problems = errors.ToDictionary(error => error.Line);
        AssociatedObject!.TextArea.TextView.Redraw();
    }

    private void RestoreFocus(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentViewModel.IsBusy) && !_workspace.Files.IsBusy)
            AssociatedObject!.TextArea.Focus();
    }

    private void Select(int offset, int length)
    {
        var editor = AssociatedObject!;
        editor.TextArea.Focus();
        editor.Select(offset, length);
        editor.TextArea.Caret.BringCaretToView();
    }
}
