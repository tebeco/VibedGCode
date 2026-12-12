using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using GCode.Editor.Features.Machine;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class MachineTests(EditorSession session)
{
    [Fact]
    public Task Turning_and_drilling_demos_use_the_same_vertical_turn() => session.Run((window, editor) =>
    {
        var machine = ((WorkspaceViewModel)window.DataContext!).Machine;
        Click(window, "TurnDemo");
        Assert.Equal(MachineDefinition.VerticalTurn, machine.Definition);
        Assert.Equal(CutterKind.Turn, machine.Tool.Kind);
        Assert.Contains("G3 X6 Z-4", editor.Text);
        int original = machine.Stock.RemainingCells;
        machine.PlayCommand.Execute(null);
        machine.Advance(60);
        Assert.Null(machine.Error);
        Assert.True(machine.Stock.RemainingCells < original);

        Click(window, "DrillDemo");
        Assert.Equal(MachineDefinition.VerticalTurn, machine.Definition);
        Assert.Equal(CutterKind.Drill, machine.Tool.Kind);
        Assert.Equal(original, machine.Stock.RemainingCells);
        machine.PlayCommand.Execute(null);
        machine.Advance(60);
        Assert.Null(machine.Error);
        var drilled = machine.Stock.Cells.ToArray();
        Click(window, "MillDemo");
        Assert.Equal(MachineDefinition.VerticalMill, machine.Definition);
        Click(window, "DrillDemo");
        machine.PlayCommand.Execute(null);
        machine.Advance(60);
        Assert.True(machine.Stock.Cells.SequenceEqual(drilled));
    });

    [Fact]
    public Task Demo_buttons_switch_tools_and_preserve_unconfirmed_edits() => session.Run((window, editor) =>
    {
        var m = ((WorkspaceViewModel)window.DataContext!).Machine;
        Click(window, "MillDemo");
        Assert.Equal(CutterKind.Mill, m.Tool.Kind);
        Assert.Contains("G3 X22", editor.Text);
        Assert.False(editor.IsModified);
        editor.Text = "G1 X12";
        Click(window, "MillDemo");
        var prompt = Assert.Single(window.OwnedWindows);
        prompt.Close();
        Assert.Equal("G1 X12", editor.Text);
    });

    [Fact]
    public Task Camera_gestures_change_only_the_requested_transform() => session.Run((window, editor) =>
    {
        var viewport = Viewport(window);
        Assert.True(viewport.Bounds.Width > 400);
        Assert.True(viewport.TranslatePoint(default, window)!.Value.X < editor.TranslatePoint(default, window)!.Value.X);
        var camera = ((WorkspaceViewModel)window.DataContext!).Machine.Camera;
        var home = camera.TowardViewer;
        Drag(window, viewport, RawInputModifiers.None);
        var rotated = camera.TowardViewer;
        Assert.NotEqual(home, rotated);
        Drag(window, viewport, RawInputModifiers.Control);
        Assert.Equal(new Vector2(30, -20), camera.Pan);
        Drag(window, viewport, RawInputModifiers.Meta);
        Assert.True(camera.Zoom > 1);
        Assert.Equal(rotated, camera.TowardViewer);

        Click(window, "CenterView");
        Assert.Equal(rotated, camera.TowardViewer);
        Assert.Equal(1, camera.Zoom);
        Assert.Equal(Vector2.Zero, camera.Pan);
        Click(window, "ResetView");
        Assert.Equal(home, camera.TowardViewer);
        Assert.True(camera.Up.Z > 0);
    });

    [Fact]
    public Task Playback_clock_highlights_the_program_without_moving_the_caret() => session.RunAsync(async (window, editor) =>
    {
        var m = ((WorkspaceViewModel)window.DataContext!).Machine;
        int caret = editor.CaretOffset;
        Assert.Equal(1, m.NextLine);
        var moving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m.PropertyChanged += (_, _) =>
        {
            if (m.ActiveLine == 2 && m.NextLine == 3)
                moving.TrySetResult();
        };
        Click(window, "PlayButton");
        await moving.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Click(window, "PlayButton");
        Assert.False(m.IsPlaying);
        Assert.Equal(caret, editor.CaretOffset);
        var paused = m.Position;
        m.Advance(10);
        Assert.Equal(paused, m.Position);
        m.StepCommand.Execute(null);
        Assert.Equal(3, m.NextLine);
        Assert.Equal(new Vector3(-20, -12, 6), m.Position);
    });

    [Fact]
    public Task Four_drilled_pockets_remain_visible_after_the_spindle_retracts() => session.Run((window, editor) =>
    {
        var m = ((WorkspaceViewModel)window.DataContext!).Machine;
        int initial = m.Stock.RemainingCells;
        int initialPixels = CutPixels(window);
        m.PlayCommand.Execute(null);
        m.Advance(60);
        Assert.Equal(1, m.Progress);
        Assert.Equal(6, m.Position.Z);
        Assert.True(m.Stock.RemainingCells < initial);
        Assert.True(CutPixels(window) > initialPixels + 500);
        foreach (float x in new[] { -20f, 20f })
        foreach (float y in new[] { -12f, 12f })
        {
            int i = (int)((x - m.Stock.Min.X) / m.Stock.CellSize.X);
            int j = (int)((y - m.Stock.Min.Y) / m.Stock.CellSize.Y);
            Assert.True(m.Stock.IsCut(i, j, m.Stock.CountZ - 1));
            Assert.True(m.Stock.IsSolid(i, j, 0));
        }
        m.RewindCommand.Execute(null);
        Assert.Equal(initial, m.Stock.RemainingCells);
        Assert.Equal(initialPixels, CutPixels(window));
        m.PlayCommand.Execute(null);
        m.Advance(3);
        editor.Text = "G0 X";
        Assert.False(m.IsPlaying);
        Assert.Equal(initial, m.Stock.RemainingCells);
        m.PlayCommand.Execute(null);
        Assert.Contains("Line 1", m.Error);
    });

    [Fact]
    public Task Imported_STL_can_be_milled_and_replaced_with_a_sized_block() => session.OnUIThread(async () =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "stock.stl");
        var code = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "mill.gcode"),
            TestContext.Current.CancellationToken);
        var m = new MachineViewModel(new TextDocument(code), () => Task.FromResult<string?>(path));
        await m.ImportStlCommand.ExecuteAsync(null);
        Assert.Null(m.Error);
        Assert.Equal("stock.stl", m.StockName);
        Assert.False(m.Stock.IsSolid(0, 0, 1));
        int before = m.Stock.RemainingCells;
        m.Kind = CutterKind.Mill;
        m.Flutes = 3;
        m.Diameter = 6;
        m.Length = 12;
        m.ApplyToolCommand.Execute(null);
        Assert.Equal(new Cutter(CutterKind.Mill, 3, 6, 12), m.Tool);
        m.PlayCommand.Execute(null);
        m.Advance(60);
        Assert.Null(m.Error);
        Assert.True(m.Stock.RemainingCells < before);
        Assert.True(m.Stock.IsSolid(m.Stock.CountX / 2, m.Stock.CountY / 2, m.Stock.CountZ - 1));

        path = Path.Combine(AppContext.BaseDirectory, "mill.gcode");
        var previous = m.Stock;
        await m.ImportStlCommand.ExecuteAsync(null);
        Assert.NotNull(m.Error);
        Assert.Same(previous, m.Stock);
        (m.Width, m.Depth, m.Thickness) = (100, 50, 20);
        m.CreateBlockCommand.Execute(null);
        Assert.Equal(new Vector3(-50, -25, -20), m.Stock.Min);
        Assert.Equal(0, m.Progress);
        Assert.Null(m.Error);
    });

    private static Image Viewport(Window window) =>
        window.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "MachineViewport");

    private static int CutPixels(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        var image = Assert.IsType<WriteableBitmap>(Viewport(window).Source);
        using var buffer = image.Lock();
        var pixels = new int[buffer.RowBytes * buffer.Size.Height / 4];
        Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
        return pixels.Count(pixel => ((pixel >> 8) & 255) > 2 * ((pixel >> 16) & 255));
    }

    private static void Drag(Window window, Image image, RawInputModifiers modifier)
    {
        var from = image.TranslatePoint(new Point(230, 160), window)!.Value;
        var to = from + new Point(30, -20);
        window.MouseDown(from, MouseButton.Left, modifier);
        window.MouseMove(to, modifier | RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left, modifier);
    }

    private static void Click(Window window, string name)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
        var p = button.TranslatePoint(new Point(12, 10), window)!.Value;
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
    }
}
