using System.Xml;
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

    public bool IsXml
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ScheduleCheck();
        }
    }

    public ProblemsViewModel(TextDocument document, EditingViewModel editing)
    {
        _document = document;
        _editing = editing;
        Items = GCodeLanguage.Diagnose(document.Text);
        document.TextChanged += (_, _) => ScheduleCheck();
    }

    private async void ScheduleCheck()
    {
        _pending?.Cancel();
        using var check = _pending = new CancellationTokenSource();
        if (Items.Count > 0) Items = [];
        try
        {
            await Task.Delay(180, check.Token);
            var text = _document.Text;
            bool xml = IsXml;
            var errors = await Task.Run(() => xml ? DiagnoseXml(text) : GCodeLanguage.Diagnose(text), check.Token);
            if (!check.IsCancellationRequested)
                Items = errors;
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { }
        catch (XmlException error)
        {
            if (check.IsCancellationRequested) return;
            // XML reports one-based positions, sometimes at EOF or zero for document-wide errors.
            var line = _document.GetLineByNumber(Math.Clamp(error.LineNumber, 1, _document.LineCount));
            int column = Math.Clamp(error.LinePosition - 1, 0, line.Length);
            int length = column == line.Length ? 0 : char.IsSurrogatePair(_document.GetText(line), column) ? 2 : 1;
            Items = [new(line.LineNumber - 1, column, length, error.Message)];
        }
        finally
        {
            if (_pending == check)
                _pending = null;
        }
    }

    private static IReadOnlyList<CodeDiagnostic> DiagnoseXml(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1024 * 1024
        });
        while (reader.Read()) { }
        return [];
    }

    [RelayCommand]
    private void GoTo(CodeDiagnostic problem)
    {
        if (_pending is null && Items.Contains(problem))
            _editing.Select(_document.GetLineByNumber(problem.Line + 1).Offset + problem.Column, problem.Length);
    }
}
