using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Editor.Features.Editing;
using GCode.Language;

namespace GCode.Editor.Features.Completion;

public sealed partial class CompletionViewModel(TextDocument document, EditingViewModel editing) : ObservableObject
{
    public event Action? Opened;

    [ObservableProperty]
    public partial IReadOnlyList<CodeCompletion> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SuggestCommand))]
    public partial bool IsEnabled { get; set; } = true;

    [RelayCommand(CanExecute = nameof(IsEnabled))]
    private void Suggest() => Show(automatic: false);

    public void Show(bool automatic)
    {
        if (!IsEnabled) return;
        string text = editing.CurrentLine;
        int column = editing.Column - 1;
        var items = GCodeLanguage.Complete(text, column);
        if (items.Count == 0 || (automatic && ShouldStayClosed(text, column, items[0])))
        {
            Dismiss();
            return;
        }

        SelectedIndex = -1;
        Items = items;
        SelectedIndex = 0;
        IsOpen = true;
        Opened?.Invoke();
    }

    // Let Enter start a new line after a fully typed word.
    private static bool ShouldStayClosed(string text, int column, CodeCompletion first) =>
        string.IsNullOrWhiteSpace(text) || first.InsertText.StartsWith(' ') ||
        text.AsSpan(first.Start, column - first.Start).Equals(first.Label, StringComparison.OrdinalIgnoreCase);

    public void Dismiss() => IsOpen = false;

    [RelayCommand]
    public void Accept(CodeCompletion item)
    {
        if (!IsEnabled || !IsOpen || !Items.Contains(item))
            return;

        Dismiss();
        int start = document.GetLineByNumber(editing.Line).Offset + item.Start;
        document.Replace(start, item.Length, item.InsertText);
        editing.Select(start + item.InsertText.Length);
    }
}
