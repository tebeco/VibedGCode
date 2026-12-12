using AvaloniaEdit.Document;
using GCode.Editor.Features.Documents;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class DocumentTests(EditorSession session)
{
    [Fact]
    public void Undoing_to_the_initial_buffer_clears_the_dirty_marker()
    {
        var buffer = new TextDocument("G90");
        var files = new DocumentViewModel(buffer, new Dialogs());

        buffer.Insert(3, "\nX1");
        Assert.True(files.IsModified);
        Assert.StartsWith("*Untitled.gcode", files.Title);

        buffer.UndoStack.Undo();
        Assert.False(files.IsModified);
        Assert.StartsWith("Untitled.gcode", files.Title);
    }

    [Theory]
    [InlineData(SaveChoice.Cancel)]
    [InlineData(SaveChoice.Save)] // The save picker is cancelled.
    public async Task Cancelling_either_prompt_preserves_the_document(SaveChoice choice)
    {
        var buffer = new TextDocument();
        var files = new DocumentViewModel(buffer, new Dialogs(choice));
        buffer.Text = "G1 X5";

        await files.NewCommand.ExecuteAsync(null);

        Assert.False(await files.CanCloseAsync());
        Assert.Equal("G1 X5", buffer.Text);
        Assert.True(files.IsModified);
        Assert.False(files.IsBusy);
    }

    [Fact]
    public async Task Failed_open_keeps_edits_until_the_user_confirms_a_new_document()
    {
        var buffer = new TextDocument();
        var dialogs = new Dialogs(SaveChoice.Discard);
        var files = new DocumentViewModel(buffer, dialogs);
        buffer.Text = "G0 X2";

        await files.OpenCommand.ExecuteAsync(null);
        Assert.Equal("Unavailable file", dialogs.Error);
        Assert.Equal("G0 X2", buffer.Text);
        Assert.True(files.IsModified);

        await files.NewCommand.ExecuteAsync(null);
        Assert.Empty(buffer.Text);
        Assert.False(files.IsModified);
        Assert.False(buffer.UndoStack.CanUndo);
    }

    [Fact]
    public Task Save_and_reopen_preserve_UTF8_and_CRLF() => session.OnUIThread(async () =>
    {
        const string text = "G90 ; départ\r\nG0 X10 Y5\r\n";
        string path = Path.GetTempFileName();
        try
        {
            var dialogs = new Dialogs(path: path);
            var files = new DocumentViewModel(new TextDocument(text), dialogs);
            await files.SaveAsCommand.ExecuteAsync(null);
            Assert.Equal(path, files.FilePath);
            Assert.False(files.IsModified);

            var reopened = new TextDocument();
            var reader = new DocumentViewModel(reopened, dialogs);
            await reader.OpenCommand.ExecuteAsync(null);
            Assert.Equal(text, reopened.Text);
            Assert.False(reader.IsModified);
        }
        finally
        {
            File.Delete(path);
        }
    });

    private sealed class Dialogs(SaveChoice choice = SaveChoice.Cancel, string? path = null) : IDocumentDialogs
    {
        public string? Error { get; private set; }
        public Task<SaveChoice> ConfirmSaveAsync(string fileName) => Task.FromResult(choice);
        public Task<string?> SavePathAsync(string suggestedName) => Task.FromResult(path);
        public Task<string?> OpenPathAsync() => path is null
            ? throw new IOException("Unavailable file") : Task.FromResult<string?>(path);

        public Task ShowErrorAsync(string message)
        {
            Error = message;
            return Task.CompletedTask;
        }
    }
}
