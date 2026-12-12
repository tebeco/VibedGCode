using System.Text;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Simulation;

namespace GCode.Editor.Features.Documents;

public sealed partial class DocumentViewModel : ObservableObject
{
    private static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);
    private readonly TextDocument _document;
    private readonly IDocumentDialogs _dialogs;
    internal Func<GCodeProject, Task> ProjectOpenedAsync { get; set; } = _ => Task.CompletedTask;
    internal event Action? ProjectClosed;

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
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(SaveAsCommand))]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    public partial bool IsProject { get; private set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(IsReadOnly), nameof(IsEditingProject), nameof(Title))]
    public partial string? EditPath { get; private set; }
    public bool IsReadOnly => IsProject && EditPath is null;
    public bool IsEditingProject => EditPath is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewCommand), nameof(OpenCommand), nameof(SaveCommand), nameof(SaveAsCommand))]
    public partial bool IsBusy { get; private set; }

    public bool IsModified => !_document.UndoStack.IsOriginalFile;
    public string FileName => Path.GetFileName(FilePath) ?? "Untitled.gcode";
    public string Title => $"{(IsModified ? "*" : "")}{Path.GetFileName(EditPath) ?? FileName} — GCode Editor";
    private bool IsIdle => !IsBusy;
    private bool CanSave => IsIdle && !IsReadOnly;
    private bool CanSaveAs => IsIdle && !IsProject;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task NewAsync() => RunAsync(() => ReplaceAsync(open: false));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task OpenAsync() => RunAsync(() => ReplaceAsync(open: true));

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => RunAsync(() => WriteAsync(saveAs: false));

    [RelayCommand(CanExecute = nameof(CanSaveAs))]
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

        return await _dialogs.ConfirmSaveAsync(Path.GetFileName(EditPath) ?? FileName) switch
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

        if (path is not null && Path.GetExtension(path).Equals(".gcodeproj", StringComparison.OrdinalIgnoreCase))
            await OpenProjectAsync(await Task.Run(() => GCodeProject.Load(path)));
        else
            Replace(path is null ? string.Empty : await File.ReadAllTextAsync(path, Utf8), path);
        return true;
    }

    internal void SetProjectPath(string path)
    {
        EditPath = null;
        IsProject = true;
        FilePath = path;
    }

    private Task OpenProjectAsync(GCodeProject project)
    {
        SetProjectPath(project.FilePath);
        return ProjectOpenedAsync(project);
    }

    internal void BeginEdit(string path) => EditPath = path;

    internal Task<bool> EndEditAsync(string original) => RunAsync(async () =>
    {
        if (!await ConfirmChangesAsync()) return false;
        if (IsEditingProject)
        {
            SetText(original);
            EditPath = null;
        }
        return true;
    });

    private void Replace(string text, string? path)
    {
        if (IsProject)
        {
            EditPath = null;
            IsProject = false;
            ProjectClosed?.Invoke();
        }
        SetText(text);
        FilePath = path;
    }

    internal void SetText(string text)
    {
        _document.Text = text;
        _document.UndoStack.ClearAll();
        _document.UndoStack.MarkAsOriginalFile();
    }

    private async Task<bool> WriteAsync(bool saveAs)
    {
        if (IsProject)
        {
            if (saveAs || EditPath is not { } target) return false;
            // Validate every affected operation before replacing either XML or G-code.
            string source = _document.Text;
            var updated = await Task.Run(() => GCodeProject.Load(FilePath!, target, source));
            await File.WriteAllTextAsync(target, source, Utf8);
            await OpenProjectAsync(updated);
            return true;
        }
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
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                                      or NotSupportedException or ArgumentException)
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
