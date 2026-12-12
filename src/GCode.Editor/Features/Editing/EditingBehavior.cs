using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Xaml.Interactivity;
using AvaloniaEdit;
using GCode.Editor.Features.Documents;
using GCode.Editor.Features.Explorer;
using GCode.Editor.Features.Machine;

namespace GCode.Editor.Features.Editing;

/// <summary>Bridges the AvaloniaEdit caret, text rendering and focus APIs to the workspace.</summary>
public sealed class EditingBehavior : Behavior<TextEditor>
{
    public GCodeColorizer Colorizer { get; set; } = null!;
    public IBrush ActiveLineBrush { get; set; } = Brush.Parse("#59DDC3");
    public IBrush NextLineBrush { get; set; } = Brush.Parse("#FFBB5C");
    private PlaybackLineRenderer _playback = null!;
    private WorkspaceViewModel _workspace = null!;
    private Window _window = null!;

    protected override void OnAttachedToVisualTree()
    {
        var editor = AssociatedObject!;
        _workspace = (WorkspaceViewModel)editor.DataContext!;
        var area = editor.TextArea;
        area.TextView.LineTransformers.Add(Colorizer);
        _playback = new PlaybackLineRenderer(_workspace.Machine, ActiveLineBrush, NextLineBrush);
        area.TextView.BackgroundRenderers.Add(_playback);
        _workspace.Explorer.PropertyChanged += TabChanged;
        Colorizer.Problems = _workspace.Problems.Items.ToDictionary(error => error.Line);
        UpdateTab();
        _workspace.Machine.PropertyChanged += FollowPlayback;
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
        area.TextView.BackgroundRenderers.Remove(_playback);
        _workspace.Explorer.PropertyChanged -= TabChanged;
        _workspace.Machine.PropertyChanged -= FollowPlayback;
        area.Caret.PositionChanged -= CaretMoved;
        _workspace.Editing.SelectionRequested -= Select;
        _workspace.Problems.PropertyChanged -= MarkProblems;
        _workspace.Files.PropertyChanged -= RestoreFocus;
        _window.Opened -= FocusEditor;
    }

    private void FocusEditor(object? sender, EventArgs e) => AssociatedObject!.TextArea.Focus();

    private void CaretMoved(object? sender, EventArgs e) =>
        _workspace.Editing.UpdateCursor(AssociatedObject!.CaretOffset);

    private void TabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.IsXml) or nameof(ExplorerViewModel.ShowPlaybackLines))
            UpdateTab();
    }

    private void UpdateTab()
    {
        Colorizer.IsXml = _workspace.Explorer.IsXml;
        _playback.IsVisible = !Colorizer.IsXml && _workspace.Explorer.ShowPlaybackLines;
        AssociatedObject!.TextArea.TextView.Redraw();
    }

    private void FollowPlayback(object? sender, PropertyChangedEventArgs e)
    {
        if (!_playback.IsVisible || e.PropertyName is not (nameof(MachineViewModel.ActiveLine) or nameof(MachineViewModel.NextLine)))
            return;

        var editor = AssociatedObject!;
        var view = editor.TextArea.TextView;
        view.InvalidateVisual();
        var machine = _workspace.Machine;
        if ((!machine.IsPlaying && machine.Progress == 0) ||
            (machine.ActiveLine ?? machine.NextLine) is not int line || line > editor.LineCount)
            return;

        var row = view.GetVisualLine(line);
        if (row is null || row.VisualTop < view.VerticalOffset ||
            row.VisualTop + row.Height > view.VerticalOffset + view.Bounds.Height)
            editor.ScrollToLine(line);
    }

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
