using System.Text;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GCode.Editor.Features.Documents;

public sealed partial class DocumentViewModel : ObservableObject
{
    private static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);
    private readonly TextDocument _document;
    private readonly IDocumentDialogs _dialogs;

    public DocumentViewModel(TextDocument document, IDocumentDialogs dialogs)
    {
        _document = document;
        _dialogs = dialogs;
        document.UndoStack.MarkAsOriginalFile();
        document.UndoStack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UndoStack.IsOriginalFile))
            {
                OnPropertyChanged(nameof(IsModified));
                OnPropertyChanged(nameof(Title));
            }
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName), nameof(Title))]
    public partial string? FilePath { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewCommand), nameof(OpenCommand), nameof(SaveCommand), nameof(SaveAsCommand))]
    public partial bool IsBusy { get; private set; }

    public bool IsModified => !_document.UndoStack.IsOriginalFile;
    public string FileName => Path.GetFileName(FilePath) ?? "Untitled.gcode";
    public string Title => $"{(IsModified ? "*" : "")}{FileName} — GCode Editor";
    private bool IsIdle => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task NewAsync() => RunAsync(() => ReplaceAsync(open: false));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task OpenAsync() => RunAsync(() => ReplaceAsync(open: true));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SaveAsync() => RunAsync(() => WriteAsync(saveAs: false));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SaveAsAsync() => RunAsync(() => WriteAsync(saveAs: true));

    public Task<bool> CanCloseAsync() => RunAsync(ConfirmChangesAsync);

    public Task<bool> LoadExampleAsync(string text) => RunAsync(async () =>
    {
        if (!await ConfirmChangesAsync()) return false;
        Replace(text, null);
        return true;
    });

    private async Task<bool> ConfirmChangesAsync()
    {
        if (!IsModified)
            return true;

        return await _dialogs.ConfirmSaveAsync(FileName) switch
        {
            SaveChoice.Save => await WriteAsync(saveAs: false),
            SaveChoice.Discard => true,
            _ => false
        };
    }

    private async Task<bool> ReplaceAsync(bool open)
    {
        if (!await ConfirmChangesAsync())
            return false;

        string? path = open ? await _dialogs.OpenPathAsync() : null;
        if (open && path is null)
            return false;

        Replace(path is null ? string.Empty : await File.ReadAllTextAsync(path, Utf8), path);
        return true;
    }

    private void Replace(string text, string? path)
    {
        _document.Text = text;
        _document.UndoStack.ClearAll();
        _document.UndoStack.MarkAsOriginalFile();
        FilePath = path;
    }

    private async Task<bool> WriteAsync(bool saveAs)
    {
        string? path = saveAs || FilePath is null ? await _dialogs.SavePathAsync(FileName) : FilePath;
        if (path is null)
            return false;

        await File.WriteAllTextAsync(path, _document.Text, Utf8);
        FilePath = path;
        _document.UndoStack.MarkAsOriginalFile();
        return true;
    }

    private async Task<bool> RunAsync(Func<Task<bool>> action)
    {
        if (IsBusy)
            return false;

        IsBusy = true;
        try
        {
            return await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            await _dialogs.ShowErrorAsync(error.Message);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
