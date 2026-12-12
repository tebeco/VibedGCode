namespace GCode.Editor.Features.Documents;

public enum SaveChoice { Cancel, Discard, Save }

public interface IDocumentDialogs
{
    Task<string?> OpenPathAsync();
    Task<string?> SavePathAsync(string suggestedName);
    Task<SaveChoice> ConfirmSaveAsync(string fileName);
    Task ShowErrorAsync(string message);
}
