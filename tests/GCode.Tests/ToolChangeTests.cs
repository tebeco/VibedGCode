using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class ToolChangeTests
{
    private static readonly ToolSet Tools = new(MachineDefinition.VerticalTurn,
    [
        new(1, ToolLibrary.Get("drill-3")),
        new(2, ToolLibrary.Get("drill-8")),
        new(3, ToolLibrary.Get("turn-3"))
    ]);

    private static IReadOnlyList<Motion> Plan(string code) =>
        Tools.Machine.CreatePlan(GCodeParser.Parse(code), Tools, Tools.Get(1), MachineDefinition.Start);

    [Fact]
    public void Selection_waits_for_M6_and_the_new_tool_applies_to_the_whole_block()
    {
        var plan = Plan("""
            T2
            G91 G1 X5 F60
            M6
            X1
            G18 G90 M6 T3
            G3 X5 Z5 I-1
            G17 G81 X4 Y2 R2 Z-2 T1 M6
            G80
            """);

        Assert.All(plan.Take(2), m => Assert.Same(Tools.Get(1), m.Tool));
        Assert.Same(Tools.Get(2), plan[2].Tool);
        Assert.Same(Tools.Get(2), plan[3].Tool);
        Assert.Equal(new Vector3(6, 0, 6), plan[3].End);
        Assert.Equal(1, plan[3].Seconds); // Incremental positioning, feed and motion mode survive M6.
        Assert.True(plan.Count(m => m.LineNumber == 6) > 1);
        Assert.All(plan.Where(m => m.LineNumber is 5 or 6), m => Assert.Same(Tools.Get(3), m.Tool));
        Assert.All(plan.Where(m => m.LineNumber >= 7), m => Assert.Same(Tools.Get(1), m.Tool));
        Assert.Equal(new Vector3(4, 2, 5), plan[^1].End); // Retract to the Z reached by the arc.
    }

    [Theory]
    [InlineData("T0")]
    [InlineData("T-1")]
    [InlineData("T1.5 M6")]
    [InlineData("T2147483648 M6")]
    [InlineData("T2 T1 M6")]
    [InlineData("T2 M6 M6")]
    [InlineData("M6")]
    [InlineData("T99 M6")]
    [InlineData("T3 M6 G0 Y4")]
    [InlineData("T3 M6 G0 X251")]
    public void Invalid_tool_selection_or_travel_identifies_the_source_line(string block)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Plan($"G90\n{block}"));
        Assert.StartsWith("Line 2:", error.Message);
    }

    [Fact]
    public void Switching_from_an_indexed_hole_to_turning_requires_a_centered_Y_axis()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Plan("G0 Y1\nT3 M6 G0 Y0"));
        Assert.Contains("Line 2", error.Message);
        Assert.Contains("X and Z", error.Message);
    }

    [Fact]
    public void Manual_preview_ignores_tool_numbers_and_program_end_stops_validation()
    {
        var manual = Tools.Machine.CreatePlan(GCodeParser.Parse("T99 M6"), Tools.Get(1).Cutter,
            MachineDefinition.Start);
        Assert.Null(Assert.Single(manual).Tool);
        Assert.Single(Plan("M30\nT99 M6"));
    }

    [Fact]
    public async Task Tool_change_updates_the_mounted_cutter_mid_block_and_seek_rebuilds_the_machining_input()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string Write(string name, string text)
            {
                string path = Path.Combine(directory.FullName, name);
                File.WriteAllText(path, text);
                return path;
            }
            Write("part.stl", """
                solid tetrahedron
                facet normal 0 0 0 outer loop vertex 0 0 0 vertex 0 40 0 vertex 40 0 0 endloop endfacet
                facet normal 0 0 0 outer loop vertex 0 0 0 vertex 40 0 0 vertex 0 0 12 endloop endfacet
                facet normal 0 0 0 outer loop vertex 0 0 0 vertex 0 0 12 vertex 0 40 0 endloop endfacet
                facet normal 0 0 0 outer loop vertex 40 0 0 vertex 0 40 0 vertex 0 0 12 endloop endfacet
                endsolid tetrahedron
                """);
            Write("mill.xml", """<MachineDefinition TypeId="Mill" Name="Mill" />""");
            Write("bore.gcode", "G81 X-15 Y-15 Z-11 R1\nG80\nT2\nM6\nG81 Z-11 R1\nM30");
            Write("hole.gcode", "G81 X-6 Y-15 Z-11 R1");
            var project = GCodeProject.Load(Write("part.gcodeproj", """
                <Project>
                  <ItemGroup>
                    <Stl Include="part.stl" />
                    <MachineDefinition Include="mill.xml" />
                  </ItemGroup>
                  <ToolSet Id="Drills" MachineDefinition="Mill">
                    <Tool Id="1" ToolModel="drill-3" />
                    <Tool Id="2" ToolModel="drill-8" />
                  </ToolSet>
                  <Playlist>
                    <Machining Id="bore" MachineDefinition="Mill" ToolSet="Drills">
                      <InputModel Stl="Stock" />
                      <GCode Include="bore.gcode" ToolId="1" />
                    </Machining>
                    <Machining Id="hole" MachineDefinition="Mill" ToolSet="Drills">
                      <InputModel Output="bore" />
                      <GCode Include="hole.gcode" ToolId="1" />
                    </Machining>
                  </Playlist>
                </Project>
                """));
            var player = new ProgramPlayer(project);
            var stock = project.Model.Stock;
            int original = stock.RemainingCells;
            Assert.Equal(1, player.ActiveTool?.Id);
            player.Step();
            int pilot = stock.RemainingCells;
            Assert.True(pilot < original);
            player.Step();
            player.Step();
            Assert.Equal(1, player.ActiveTool?.Id);
            player.Advance(.05);
            Assert.Equal(4, player.ActiveLine);
            Assert.Equal(2, player.ActiveTool?.Id);
            player.Step();
            Assert.Equal(pilot, stock.RemainingCells);
            player.Step();
            Assert.True(stock.RemainingCells < pilot);
            player.Step();
            Assert.Equal(1, player.MachiningIndex);
            Assert.Equal(1, player.ActiveTool?.Id);
            var firstPass = stock.Cells.ToArray();
            var progress = player.Progress;
            player.Advance(100);
            Assert.True(player.IsComplete);
            Assert.False(stock.Cells.SequenceEqual(firstPass));

            var token = TestContext.Current.CancellationToken;
            await player.SeekMachiningAsync(1, token);
            Assert.Equal(progress, player.Progress);
            Assert.Equal(MachineDefinition.Start, player.Position);
            Assert.Equal(1, player.NextLine);
            Assert.Equal(1, player.ActiveTool?.Id);
            Assert.True(stock.Cells.SequenceEqual(firstPass));
            await player.SeekMachiningAsync(0, token);
            Assert.Equal(original, stock.RemainingCells);
            Assert.Equal(0, player.Progress);
            player.Advance(project.Playlist[0].Motions.Where(m => m.LineNumber <= 4).Sum(m => m.Seconds));
            Assert.Equal(2, player.ActiveTool?.Id);
            player.Reset();
            Assert.Equal(1, player.ActiveTool?.Id);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => player.SeekMachiningAsync(2, token));
        }
        finally { directory.Delete(recursive: true); }
    }
}
