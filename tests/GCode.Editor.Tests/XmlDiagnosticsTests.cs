using AvaloniaEdit.Document;
using GCode.Editor.Features.Diagnostics;
using GCode.Editor.Features.Editing;
using GCode.Language;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class XmlDiagnosticsTests(EditorSession session)
{
    [Theory]
    [InlineData("<Project>\r\n</Program>", 1)]
    [InlineData("<!DOCTYPE Project><Project/>", 0)]
    [InlineData("<Project>\n", 1)]
    public Task Switching_to_XML_clears_old_errors_and_keeps_navigation_in_the_buffer(string text, int line) =>
        session.OnUIThread(async () =>
        {
            var document = new TextDocument(text);
            var editing = new EditingViewModel(document);
            var problems = new ProblemsViewModel(document, editing);
            var diagnosed = new TaskCompletionSource<CodeDiagnostic>(TaskCreationOptions.RunContinuationsAsynchronously);
            problems.PropertyChanged += (_, _) =>
            {
                if (problems.Items is [var error])
                    diagnosed.TrySetResult(error);
            };

            problems.IsXml = true;
            Assert.Empty(problems.Items);
            var error = await diagnosed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(line, error.Line);
            problems.GoToCommand.Execute(error);
            Assert.Equal(line + 1, editing.Line);
            Assert.Equal(error.Column + 1, editing.Column);
            Assert.InRange(editing.Offset + error.Length, 0, document.TextLength);

            problems.IsXml = false;
            document.Text = "G90";
            Assert.Empty(problems.Items);
        });
}
