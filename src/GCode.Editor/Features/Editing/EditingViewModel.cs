using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GCode.Editor.Features.Editing;

public sealed partial class EditingViewModel : ObservableObject
{
    private readonly TextDocument _document;

    public EditingViewModel(TextDocument document)
    {
        _document = document;
        document.UndoStack.PropertyChanged += (_, _) =>
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        };
        document.TextChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(LineCount));
            UpdateCursor(Math.Min(Offset, document.TextLength));
        };
    }

    public event Action? CursorChanged;
    public event Action<int, int>? SelectionRequested;
    public int Offset { get; private set; }
    public string CurrentLine => _document.GetText(_document.GetLineByOffset(Offset));
    public string LineCount => _document.LineCount == 1 ? "1 line" : $"{_document.LineCount} lines";

    [ObservableProperty]
    public partial int Line { get; private set; }

    [ObservableProperty]
    public partial int Column { get; private set; }

    public void UpdateCursor(int offset)
    {
        Offset = offset;
        var location = _document.GetLocation(offset);
        Line = location.Line;
        Column = location.Column;
        CursorChanged?.Invoke();
    }

    public void Select(int offset, int length = 0)
    {
        UpdateCursor(offset);
        SelectionRequested?.Invoke(offset, length);
    }

    private bool CanUndo => _document.UndoStack.CanUndo;
    private bool CanRedo => _document.UndoStack.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => _document.UndoStack.Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => _document.UndoStack.Redo();
}
