using Avalonia.Headless;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class EditorCommandLineTests(EditorSession session)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Starts_with_the_selected_stock_ready_for_the_first_frame(bool useExample) =>
        session.OnUIThread(() =>
        {
            string[] args = useExample ? ["--model", "Example.stl"] : [];
            int result = EditorCommandLine.Run(args, (model, project) =>
            {
                var window = new MainWindow(model, project);
                try
                {
                    var workspace = Assert.IsType<WorkspaceViewModel>(window.DataContext);
                    var machine = workspace.Machine;
                    Assert.Equal(useExample ? "Example.stl" : "Block", machine.StockName);
                    Assert.Equal(!useExample, machine.Stock.IsSolid(0, 0, 1));
                    Assert.Equal(CutterKind.Drill, machine.Kind);
                    Assert.False(machine.IsPlaying);
                    Assert.False(machine.IsLoading);
                    window.Show();
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    return 0;
                }
                finally
                {
                    window.Close();
                }
            });
            Assert.Equal(0, result);
            return Task.CompletedTask;
        });

    [Fact]
    public void Opens_a_path_with_spaces_and_a_nonstandard_extension()
    {
        string path = Path.Combine(Path.GetTempPath(), $"plate {Guid.NewGuid():N}.mesh");
        try
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Example.stl"), path);
            int result = EditorCommandLine.Run([$"--model={path}"], (model, _) =>
            {
                Assert.Equal(Path.GetFileName(path), model?.Name);
                return 0;
            });
            Assert.Equal(0, result);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Help_and_errors_exit_without_opening_a_window()
    {
        static int UnexpectedLaunch(StockModel? model, GCodeProject? project) => throw new InvalidOperationException("Unexpected launch.");
        using var output = new StringWriter();
        using var error = new StringWriter();
        int Run(params string[] args) => EditorCommandLine.Run(args, UnexpectedLaunch, output, error);

        Assert.Equal(0, Run("--help"));
        Assert.Contains("--model Example.stl", output.ToString());
        Assert.Contains("--project", output.ToString());
        Assert.Empty(error.ToString());
        Assert.Equal(2, Run("--model"));
        Assert.Equal(2, Run("--model", "  "));
        Assert.Equal(2, Run("--model", "a", "--model", "b"));
        Assert.Equal(2, Run("--project"));
        Assert.Equal(2, Run("--project", "a", "--model", "b"));
        Assert.Contains("Usage:", error.ToString());
        Assert.Equal(1, Run("--model", Path.GetRandomFileName()));
        Assert.Equal(1, Run("--model", Path.Combine(AppContext.BaseDirectory, "mill.gcode")));
        Assert.Contains("Unsupported model format", error.ToString());
        Assert.Equal(1, Run($"--project={Path.Combine(AppContext.BaseDirectory, "mill.gcode")}"));
        Assert.Contains("Cannot open project", error.ToString());
    }
}
