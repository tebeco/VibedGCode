using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using GCode.Editor.Features.Machine;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class ExplorerTests(EditorSession session)
{
    private Task WithProject(Action<MainWindow, WorkspaceViewModel> check) => session.OnUIThread(() =>
    {
        var project = GCodeProject.Load(Path.Combine(AppContext.BaseDirectory, "examples", "compact-plate.gcodeproj"));
        var window = new MainWindow(null, project);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            check(window, (WorkspaceViewModel)window.DataContext!);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Project_navigation_changes_tabs_and_preserves_playback_during_inspection() => WithProject((window, workspace) =>
    {
        var explorer = workspace.Explorer;
        var machine = workspace.Machine;
        Assert.True(explorer.IsOpen);
        Assert.True(explorer.IsPinned);
        Assert.Equal(2, explorer.Tabs.Count);
        Assert.Equal("mill.gcode", explorer.SelectedTab!.Name);
        Click(window, "ProjectSource");
        Assert.True(explorer.IsXml);
        Assert.False(explorer.ShowPlaybackLines);
        Assert.Equal(explorer.Project!.Source, workspace.Document.Text);

        Click(window, explorer.Playlist[1].SelectCommand);
        Assert.Equal(1, machine.MachiningIndex);
        Assert.Equal("holes.gcode", explorer.SelectedTab!.Name);
        Assert.True(explorer.ShowPlaybackLines);
        Assert.True(explorer.Playlist[1].IsCurrent);
        Assert.Equal(3, explorer.Tabs.Count);
        Assert.Equal(2, machine.ActiveTool!.Id);
        Assert.Equal(2, Assert.Single(explorer.CurrentMachine!.Tools, t => t.IsActive).Id);
        int original = machine.Stock.RemainingCells;
        for (int i = 0; i < 7; i++) machine.StepCommand.Execute(null);
        Assert.Equal(9, machine.NextLine);
        machine.PlayCommand.Execute(null);
        machine.Advance(.05);
        Assert.Equal(3, machine.ActiveTool!.Id);
        Assert.Equal(3, Assert.Single(explorer.CurrentMachine.Tools, t => t.IsActive).Id);
        Assert.Equal(4, machine.Tool.Radius);
        Click(window, "StockPreview");
        Assert.False(machine.IsPlaying);
        Assert.Equal(PreviewKind.Stock, machine.Preview);
        Assert.True(machine.Stock.RemainingCells > original);
        Click(window, "ReturnPreview");
        int paused = machine.Stock.RemainingCells;
        Assert.True(paused < original);

        Click(window, explorer.Machines[2].InspectCommand);
        Assert.Equal(PreviewKind.Machine, machine.Preview);
        Assert.Equal("Vertical Turn", machine.Definition.Name);
        Assert.Equal(machine.Definition, explorer.CurrentMachine.Definition);
        Assert.Null(explorer.MountedTool);
        Click(window, explorer.Machines[2].Tools[0].InspectCommand);
        Assert.Equal(PreviewKind.Tool, machine.Preview);
        Assert.Equal(CutterKind.Turn, machine.Tool.Kind);
        machine.StepCommand.Execute(null);
        Assert.Equal(PreviewKind.Playback, machine.Preview);
        Assert.Equal("Bench Mill", machine.Definition.Name);
        Assert.Equal(3, explorer.MountedTool!.Id);
        Assert.Equal(3, machine.ActiveTool.Id);
        Assert.Equal(paused, machine.Stock.RemainingCells);
        Click(window, explorer.Tabs[1].SelectCommand);
        Assert.False(explorer.ShowPlaybackLines);
        Assert.Equal("mill.gcode", explorer.SelectedTab.Name);
        machine.PlayCommand.Execute(null);
        Assert.Equal("holes.gcode", explorer.SelectedTab.Name);
        machine.Advance(120);
        Assert.Equal(6, Assert.Single(explorer.CurrentMachine.Tools, t => t.IsActive).Id);
    });

    [Fact]
    public Task Editing_a_source_locks_navigation_and_restores_the_selected_file() => WithProject((window, workspace) =>
    {
        var editor = window.FindControl<TextEditor>("Editor")!;
        Click(window, "ProjectSource");
        Click(window, "EditSource");
        Assert.False(editor.IsReadOnly);
        Assert.True(editor.WordWrap);
        Assert.False(workspace.Completion.IsEnabled);
        Assert.True(workspace.Machine.EditLocked);
        Click(window, "EndEdit");
        Assert.True(editor.IsReadOnly);
        Assert.False(workspace.Machine.EditLocked);
        Click(window, workspace.Explorer.Tabs[1].SelectCommand);
        Click(window, "EditSource");
        Assert.False(editor.IsReadOnly);
        Assert.False(editor.WordWrap);
        Assert.True(workspace.Completion.IsEnabled);
        Click(window, "EndEdit");
        Click(window, workspace.Explorer.Tabs[1].CloseCommand);
        Assert.Single(workspace.Explorer.Tabs);
        Assert.True(workspace.Explorer.IsXml);
        workspace.Machine.StepCommand.Execute(null);
        Assert.Equal("mill.gcode", workspace.Explorer.SelectedTab!.Name);
        Assert.Equal(2, workspace.Explorer.Tabs.Count);
    });

    [Fact]
    public Task Pinning_reserves_space_and_auto_hide_restores_it() => WithProject((window, workspace) =>
    {
        var explorer = workspace.Explorer;
        var editor = window.FindControl<TextEditor>("Editor")!;
        var before = editor.Bounds.Width;
        Click(window, "PinExplorer");
        Assert.False(explorer.IsPinned);
        window.MouseMove(new Point(120, 150));
        Dispatcher.UIThread.RunJobs();
        Assert.False(explorer.IsOpen);
        Assert.True(editor.Bounds.Width > before);
        Click(window, "ToggleExplorer");
        Assert.True(explorer.IsOpen);
        Click(window, "PinExplorer");
        Assert.True(explorer.IsPinned);
        Click(window, "LibraryButton");
        Assert.True(explorer.IsLibrary);
        Click(window, explorer.Library.First(t => t.Model.Id == "drill-3").InspectCommand);
        Assert.Equal(PreviewKind.Tool, workspace.Machine.Preview);
        Assert.Equal(CutterKind.Drill, workspace.Machine.Tool.Kind);
        Click(window, "CloseExplorer");
        Assert.False(explorer.IsOpen);
    });

    [Fact]
    public Task Shared_library_previews_tools_without_a_project_or_changing_the_manual_setup() =>
        session.Run((window, editor) =>
        {
            var workspace = (WorkspaceViewModel)window.DataContext!;
            var machine = workspace.Machine;
            var tool = machine.Tool;
            var original = editor.Text;
            machine.PlayCommand.Execute(null);
            machine.Advance(3);
            machine.PlayCommand.Execute(null);
            var position = machine.Position;
            Click(window, "ToggleExplorer");
            Assert.True(workspace.Explorer.IsLibrary);
            var entry = workspace.Explorer.Library.First(item => item.Model.Id == "turn-3");
            Click(window, entry.InspectCommand);
            Assert.Equal(PreviewKind.Tool, machine.Preview);
            Assert.Equal(entry.Model.Cutter, machine.Tool);
            Click(window, "ReturnPreview");
            Assert.Same(tool, machine.Tool);
            Assert.Equal(position, machine.Position);
            Assert.Equal(original, editor.Text);
        });

    private static void Click(MainWindow window, object target)
    {
        Dispatcher.UIThread.RunJobs();
        var button = window.GetVisualDescendants().OfType<Button>()
            .First(b => b.IsEffectivelyVisible && (target is string name ? b.Name == name : b.Command == target));
        button.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var where = button.TranslatePoint(new Point(10, 10), window)!.Value;
        window.MouseMove(where);
        window.MouseDown(where, MouseButton.Left);
        window.MouseUp(where, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
