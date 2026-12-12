using System.Numerics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using AvaloniaEdit;
using GCode.Editor.Features.Documents;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class ProjectPlaybackTests(EditorSession session)
{
    private static string Example(string file) => Path.Combine(AppContext.BaseDirectory, "examples", file);

    [Theory]
    [InlineData("plate.gcodeproj", 12)]
    [InlineData("compact-plate.gcodeproj", 4)]
    public Task Project_starts_paused_and_steps_over_all_programs_on_one_solid(string file, int machiningCount) => session.OnUIThread(() =>
    {
        int exitCode = EditorCommandLine.Run(["--project", Example(file)], (model, project) =>
        {
            Assert.Null(model);
            Assert.NotNull(project);
            var window = new MainWindow(model, project);
            try
            {
                window.Show();
                var workspace = Assert.IsType<WorkspaceViewModel>(window.DataContext);
                var editor = window.FindControl<TextEditor>("Editor")!;
                var machine = workspace.Machine;
                var stock = machine.Stock;
                int original = stock.RemainingCells;
                Assert.True(editor.IsReadOnly);
                Assert.False(workspace.Files.SaveCommand.CanExecute(null));
                Assert.False(workspace.Files.SaveAsCommand.CanExecute(null));
                Assert.False(workspace.Completion.SuggestCommand.CanExecute(null));
                Assert.False(machine.IsPlaying);
                Assert.Equal(file, workspace.Files.FileName);
                Assert.Equal(machiningCount, project.Playlist.Count);

                int remaining = original;
                foreach (var machining in project.Playlist)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    Assert.Same(stock, machine.Stock);
                    Assert.Same(machining.MachineDefinition, machine.Definition);
                    Assert.Equal(machining.InputModel.Face, stock.Face);
                    Assert.Contains(machining.Id, machine.MachiningLabel);
                    Assert.Contains(stock.Face.ToString(), machine.MachiningLabel);
                    Assert.Equal(machining.InitialTool.Cutter, machine.Tool);
                    Assert.Equal(machining.InitialTool.Cutter.Kind, machine.Kind);
                    Assert.Contains(Path.GetFileName(machining.GCode.FilePath), machine.MachiningLabel);
                    Assert.Equal(machining.GCode.Source, editor.Text);
                    Assert.False(workspace.Files.IsModified);
                    Assert.Equal(MachineDefinition.Start, machine.Position);
                    foreach (var line in machining.Motions.Select(m => m.LineNumber).Distinct())
                    {
                        Assert.Equal(line, machine.NextLine);
                        machine.StepCommand.Execute(null);
                    }
                    Assert.True(stock.RemainingCells < remaining);
                    remaining = stock.RemainingCells;
                }
                Assert.Equal(1, machine.Progress);
                Assert.Null(machine.NextLine);
                var finished = stock.Cells.ToArray();
                machine.PlayCommand.Execute(null);
                Assert.Equal(original, stock.RemainingCells);
                Assert.Equal(project.Playlist[0].GCode.Source, editor.Text);
                machine.Advance(project.Playlist.Sum(p => p.Motions.Sum(m => m.Seconds)) + 1);
                Assert.False(machine.IsPlaying);
                Assert.Equal(1, machine.Progress);
                Assert.True(stock.Cells.SequenceEqual(finished));
                machine.RewindCommand.Execute(null);
                Assert.Equal(original, stock.RemainingCells);
                Assert.Equal(0, machine.Progress);
                Assert.Equal(project.Playlist[0].GCode.Source, editor.Text);
                return 0;
            }
            finally { window.Close(); }
        });
        Assert.Equal(0, exitCode);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Opposite_faces_share_a_program_tab_and_keep_independent_setups() => session.OnUIThread(async () =>
    {
        var dialogs = new Dialogs { Path = Example("plate.gcodeproj") };
        var workspace = new WorkspaceViewModel(dialogs, () => Task.FromResult<string?>(null));
        await workspace.Files.OpenCommand.ExecuteAsync(null);
        var explorer = workspace.Explorer;
        var machine = workspace.Machine;
        int initial = machine.Stock.RemainingCells;

        await explorer.Playlist.Single(p => p.Machining.Id == "FrontSlots").SelectCommand.ExecuteAsync(null);
        var tab = explorer.SelectedTab;
        Assert.Equal(StockFace.Front, machine.Stock.Face);
        Assert.Equal(new Vector3(150, 20, 84), machine.Stock.Max - machine.Stock.Min);
        int beforeFront = machine.Stock.RemainingCells;
        await explorer.Playlist.Single(p => p.Machining.Id == "BackSlots").SelectCommand.ExecuteAsync(null);
        Assert.Same(tab, explorer.SelectedTab);
        Assert.Equal(StockFace.Back, machine.Stock.Face);
        Assert.True(machine.Stock.RemainingCells < beforeFront);
        var mounted = machine.Stock;
        explorer.StockCommand.Execute(null);
        Assert.Equal(StockFace.Top, machine.Stock.Face);
        Assert.Equal(initial, machine.Stock.RemainingCells);
        Assert.Contains("150 × 84 × 20", machine.PreviewDetails);
        machine.ReturnToPlaybackCommand.Execute(null);
        Assert.Same(mounted, machine.Stock);
        machine.RewindCommand.Execute(null);
        Assert.Equal(initial, machine.Stock.RemainingCells);
        Assert.Equal(StockFace.Top, machine.Stock.Face);
    });

    [Fact]
    public async Task Large_plate_returns_to_the_same_mill_to_finish_the_mounting_holes()
    {
        var project = GCodeProject.Load(Example("plate.gcodeproj"));
        var operations = project.Playlist;
        var stock = project.Model.Stock;
        Assert.Equal(new Vector3(150, 84, 20), stock.Max - stock.Min);
        Assert.Equal(6, operations.Select(p => p.InputModel.Face).Distinct().Count());
        Assert.Same(MachineType.Turn, operations[2].MachineDefinition.Type);
        Assert.Same(operations[0].MachineDefinition, operations[^2].MachineDefinition);
        Assert.Same(operations[0].ToolSet, operations[^1].ToolSet);
        Assert.Same(operations[0].InitialTool, operations[^1].InitialTool);

        var player = new ProgramPlayer(project);
        await player.SeekMachiningAsync(operations.Count - 2, TestContext.Current.CancellationToken);
        Assert.Equal(StockFace.Top, stock.Face);
        Assert.True(Cut(0, 0, -8));      // Center bore
        Assert.True(Cut(21, 0, -8));     // Bolt circle
        Assert.True(Cut(0, 13, -18));    // Underside groove
        Assert.True(Cut(0, -40, -11));   // Front and back slots
        Assert.True(Cut(0, 40, -11));
        Assert.True(Cut(-72, 0, -11));   // Left and right end slots
        Assert.True(Cut(72, 0, -11));
        Assert.False(Cut(47, 0, -4));    // Side pocket still to come
        Assert.True(Cut(56, 23, -8));    // Drilled mounting hole
        Assert.False(Cut(61, 23, -2));   // Its wider seat is still uncut

        double remaining = operations.TakeLast(2).Sum(p => p.Motions.Sum(m => m.Seconds));
        for (double t = 0; t <= remaining; t += 0.1)
            player.Advance(0.1);
        Assert.True(player.IsComplete);
        Assert.True(Cut(47, 0, -4));
        Assert.True(Cut(-47, 0, -4));
        Assert.True(Cut(61, 23, -2));
        Assert.False(Cut(61, 23, -6));
        Assert.True(Cut(21, 0, -8));

        bool Cut(float x, float y, float z)
        {
            var cell = (new Vector3(x, y, z) - stock.Min) / stock.CellSize;
            return stock.IsCut((int)cell.X, (int)cell.Y, (int)cell.Z);
        }
    }

    [Fact]
    public Task Open_project_then_new_restores_an_editable_document_and_builtin_machine() =>
        session.OnUIThread(async () =>
        {
            var dialogs = new Dialogs { Path = Example("compact-plate.gcodeproj") };
            var workspace = new WorkspaceViewModel(dialogs, () => Task.FromResult<string?>(null));
            var window = new MainWindow { DataContext = workspace };
            try
            {
                window.Show();
                var editor = window.FindControl<TextEditor>("Editor")!;
                var machine = workspace.Machine;
                var selector = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "MachineSelector");
                await workspace.Files.OpenCommand.ExecuteAsync(null);
                Assert.True(editor.IsReadOnly);
                Assert.True(machine.IsProject);
                Assert.Equal("Long Mill", machine.Definition.Name);
                Assert.Equal(CutterKind.Mill, machine.Kind);
                Assert.Same(machine.Definition, selector.SelectedItem);
                machine.PlayCommand.Execute(null);
                machine.Advance(120);
                Assert.Equal("Vertical Turn", machine.Definition.Name);
                Assert.Equal(CutterKind.Drill, machine.Kind);
                Assert.Same(machine.Definition, selector.SelectedItem);
                await workspace.Files.NewCommand.ExecuteAsync(null);
                Assert.False(editor.IsReadOnly);
                Assert.True(workspace.Files.SaveCommand.CanExecute(null));
                Assert.True(workspace.Completion.SuggestCommand.CanExecute(null));
                Assert.Empty(editor.Text);
                Assert.False(machine.IsProject);
                Assert.Same(MachineDefinition.VerticalTurn, machine.Definition);
                Assert.Same(machine.Definition, selector.SelectedItem);
                Assert.Equal(0, machine.Progress);
            }
            finally { window.Close(); }
        });

    [Fact]
    public Task Failed_project_load_keeps_the_existing_document_and_stock() => session.OnUIThread(async () =>
    {
        var dialogs = new Dialogs { Path = Path.Combine(AppContext.BaseDirectory, "missing.gcodeproj") };
        var workspace = new WorkspaceViewModel(dialogs, () => Task.FromResult<string?>(null));
        var stock = workspace.Machine.Stock;
        var source = workspace.Document.Text;
        await workspace.Files.OpenCommand.ExecuteAsync(null);
        Assert.Contains("missing.gcodeproj", dialogs.Error);
        Assert.Equal(source, workspace.Document.Text);
        Assert.Same(stock, workspace.Machine.Stock);
        Assert.False(workspace.Files.IsProject);
    });

    private sealed class Dialogs : IDocumentDialogs
    {
        public required string Path { get; init; }
        public string? Error { get; private set; }
        public Task<string?> OpenPathAsync() => Task.FromResult<string?>(Path);
        public Task<string?> SavePathAsync(string suggestedName) => throw new InvalidOperationException();
        public Task<SaveChoice> ConfirmSaveAsync(string fileName) => throw new InvalidOperationException();
        public Task ShowErrorAsync(string message)
        {
            Error = message;
            return Task.CompletedTask;
        }
    }
}
