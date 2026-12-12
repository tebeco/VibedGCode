using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;

namespace GCode.Editor.Features.Documents;

public sealed class DocumentDialogs(Window owner) : IDocumentDialogs
{
    private static readonly string[] ProgramPatterns = ["*.gcode", "*.nc", "*.tap", "*.ngc", "*.gco", "*.gc"];
    private static readonly FilePickerFileType[] FileTypes =
    [
        new("G-code") { Patterns = ProgramPatterns },
        FilePickerFileTypes.All
    ];

    public async Task<string?> OpenPathAsync()
    {
        using var file = (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open G-code or project",
            FileTypeFilter =
            [
                new("G-code and projects") { Patterns = [.. ProgramPatterns, "*.gcodeproj"] },
                new("G-code projects") { Patterns = ["*.gcodeproj"] },
                .. FileTypes
            ],
            AllowMultiple = false
        })).FirstOrDefault();
        return LocalPath(file);
    }

    public async Task<string?> OpenStockAsync()
    {
        using var file = (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import STL stock",
            FileTypeFilter = [new FilePickerFileType("STL solid") { Patterns = ["*.stl", "*.STL"] }]
        })).FirstOrDefault();
        return LocalPath(file);
    }

    public async Task<string?> SavePathAsync(string suggestedName)
    {
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save G-code", FileTypeChoices = FileTypes, SuggestedFileName = suggestedName,
            DefaultExtension = "gcode", ShowOverwritePrompt = true
        });
        return LocalPath(file);
    }

    private static string? LocalPath(IStorageFile? file) => file is null
        ? null : file.TryGetLocalPath() ?? throw new IOException("Please select a local file.");

    public Task<SaveChoice> ConfirmSaveAsync(string fileName) =>
        PromptAsync("Unsaved changes", $"Save changes to {fileName}?", isConfirmation: true);

    public Task ShowErrorAsync(string message) => PromptAsync("File error", message, isConfirmation: false);

    private Task<SaveChoice> PromptAsync(string title, string message, bool isConfirmation)
    {
        var dialog = new DocumentPrompt();
        dialog.DataContext = new DocumentPromptViewModel(title, message, isConfirmation,
            new RelayCommand<SaveChoice>(choice => dialog.Close(choice)));
        return dialog.ShowDialog<SaveChoice>(owner);
    }
}

public sealed record DocumentPromptViewModel(
    string Title, string Message, bool IsConfirmation, IRelayCommand<SaveChoice> ChooseCommand);
