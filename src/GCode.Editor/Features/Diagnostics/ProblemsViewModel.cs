using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Editor.Features.Editing;
using GCode.Language;

namespace GCode.Editor.Features.Diagnostics;

public sealed partial class ProblemsViewModel : ObservableObject
{
    private readonly TextDocument _document;
    private readonly EditingViewModel _editing;
    private CancellationTokenSource? _pending;

    [ObservableProperty]
    public partial IReadOnlyList<CodeDiagnostic> Items { get; private set; } = [];

    public ProblemsViewModel(TextDocument document, EditingViewModel editing)
    {
        _document = document;
        _editing = editing;
        Items = GCodeLanguage.Diagnose(document.Text);
        document.TextChanged += ScheduleCheck;
    }

    private async void ScheduleCheck(object? sender, EventArgs args)
    {
        _pending?.Cancel();
        using var check = _pending = new CancellationTokenSource();
        try
        {
            await Task.Delay(180, check.Token);
            var text = _document.Text;
            var errors = await Task.Run(() => GCodeLanguage.Diagnose(text), check.Token);
            if (!check.IsCancellationRequested)
                Items = errors;
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { }
        finally
        {
            if (_pending == check)
                _pending = null;
        }
    }

    [RelayCommand]
    private void GoTo(CodeDiagnostic problem)
    {
        if (_pending is null && Items.Contains(problem))
            _editing.Select(_document.GetLineByNumber(problem.Line + 1).Offset + problem.Column, problem.Length);
    }
}
