using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class TurningViewTests(EditorSession session)
{
    [Theory]
    [InlineData(CutterKind.Turn)]
    [InlineData(CutterKind.Drill)]
    public Task Vertical_turn_rotates_the_workpiece_only_with_the_turning_tool(CutterKind kind) =>
        session.Run((window, editor) =>
        {
            var machine = ((WorkspaceViewModel)window.DataContext!).Machine;
            machine.Definition = MachineDefinition.VerticalTurn;
            machine.Kind = kind;
            editor.Text = "G90\nG4 P1"; // Hold the tool above the stock while the spindle runs.
            machine.StepCommand.Execute(null);
            var before = Frame(window);
            machine.PlayCommand.Execute(null);
            machine.Advance(.1);
            machine.PlayCommand.Execute(null);
            Assert.Null(machine.Error);
            var after = Frame(window);

            // Both tools produce animation. Only the stock and table occupy
            // the lower half of the viewport in the initial camera position.
            Assert.False(before.AsSpan().SequenceEqual(after));
            int middle = before.Length / 2;
            bool stationary = before.AsSpan(middle).SequenceEqual(after.AsSpan(middle));
            Assert.Equal(kind == CutterKind.Drill, stationary);
            machine.RewindCommand.Execute(null);
            Assert.True(before.AsSpan().SequenceEqual(Frame(window)));
        });

    private static byte[] Frame(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        var viewport = window.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "MachineViewport");
        using var buffer = Assert.IsType<WriteableBitmap>(viewport.Source).Lock();
        var frame = new byte[buffer.RowBytes * buffer.Size.Height];
        Marshal.Copy(buffer.Address, frame, 0, frame.Length);
        return frame;
    }
}
