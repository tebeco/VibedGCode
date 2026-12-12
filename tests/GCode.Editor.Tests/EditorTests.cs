using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;
using GCode.Language;
using Xunit;

namespace GCode.Editor.Tests;

[CollectionDefinition]
public sealed class EditorCollection : ICollectionFixture<EditorSession>;

public sealed class EditorSession : IAsyncDisposable
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .WithInterFont().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false, ShouldRenderOnUIThread = true
        });

    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(EditorSession));

    public Task Run(Action<MainWindow, TextEditor> examine) => RunAsync((window, editor) =>
    {
        examine(window, editor);
        return Task.CompletedTask;
    });

    public Task OnUIThread(Func<Task> action) => _session.Dispatch(async () =>
    {
        await action();
        return true;
    }, TestContext.Current.CancellationToken);

    public Task RunAsync(Func<MainWindow, TextEditor, Task> examine) => OnUIThread(async () =>
    {
        var window = new MainWindow();
        window.Show();
        var editor = window.FindControl<TextEditor>("Editor")!;
        try
        {
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            await examine(window, editor);
        }
        finally
        {
            editor.IsModified = false;
            window.Close();
        }
    });

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}

[Collection<EditorCollection>]
public sealed class EditorTests(EditorSession session)
{
    [Fact]
    public Task Sample_renders_distinct_colors_and_inspects_the_current_block() => session.Run((window, editor) =>
    {
        Assert.False(editor.IsModified);
        Assert.Contains("G1 Z-10", editor.Text);
        var line = editor.TextArea.TextView.GetVisualLine(2)!;
        var colors = line.Elements.Select(e => e.TextRunProperties.ForegroundBrush).Distinct();
        Assert.True(colors.Count() >= 3);
        var words = window.FindControl<ItemsControl>("WordList")!;
        Assert.Equal(3, words.ItemCount);
        editor.CaretOffset = 0;
        Assert.Single(words.Items);
    });

    [Fact]
    public Task Typing_filters_commands_and_tab_completes_the_prefix() => session.Run((window, editor) =>
    {
        editor.Text = "";
        window.KeyTextInput("g");
        window.KeyTextInput("9");
        var list = window.FindControl<ListBox>("Suggestions")!;
        Assert.True(list.IsEffectivelyVisible);
        Assert.Equal("G90", Assert.IsType<CodeCompletion>(list.SelectedItem).Label);
        Press(window, PhysicalKey.ArrowDown);
        Press(window, PhysicalKey.Tab);
        Assert.Equal("G91", editor.Text);
        Assert.False(list.IsEffectivelyVisible);
        Assert.True(editor.IsModified);
        editor.Undo();
        Assert.Equal("g9", editor.Text);
    });

    [Fact]
    public Task Manual_completion_replaces_a_word_in_place_and_ignores_comments() => session.Run((window, editor) =>
    {
        editor.Text = "G91X2 ; G";
        editor.CaretOffset = 2;
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        Press(window, PhysicalKey.Enter);
        Assert.Equal("G90X2 ; G", editor.Text);
        editor.CaretOffset = editor.Text.Length;
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        Assert.False(window.FindControl<Border>("SuggestionPanel")!.IsVisible);
    });

    [Fact]
    public Task New_file_clears_the_sample_but_protects_unsaved_edits() => session.Run((window, editor) =>
    {
        Press(window, PhysicalKey.N, RawInputModifiers.Control);
        Assert.Empty(editor.Text);
        Assert.False(editor.CanUndo);
        window.KeyTextInput("X12");
        Press(window, PhysicalKey.N, RawInputModifiers.Control);
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Equal("Unsaved changes", dialog.Title);
        dialog.Close();
        Assert.Equal("X12", editor.Text);
    });

    [Fact]
    public Task Clicking_a_suggestion_appends_the_next_word() => session.Run((window, editor) =>
    {
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        ClickFirstRow(window, "Suggestions");
        Assert.Equal("G0 X-20 Y-12 Z", editor.Document.GetText(editor.Document.GetLineByNumber(2)));
        window.KeyTextInput("3");
        Assert.Equal("G0 X-20 Y-12 Z3", editor.Document.GetText(editor.Document.GetLineByNumber(2)));
    });

    [Fact]
    public Task Clicking_a_problem_selects_the_invalid_text() => session.RunAsync(async (window, editor) =>
    {
        var model = Assert.IsType<WorkspaceViewModel>(window.DataContext);
        var checkedDocument = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Problems.PropertyChanged += (_, _) => checkedDocument.TrySetResult();
        editor.Text = "G90\nG1 X";
        await checkedDocument.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        ClickFirstRow(window, "Problems");
        Assert.Equal("X", editor.SelectedText);
    });

    private static void ClickFirstRow(Window window, string name)
    {
        using var frame = window.CaptureRenderedFrame();
        var list = window.FindControl<ListBox>(name)!;
        var button = list.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("row"));
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
    }
}
