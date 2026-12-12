using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class GCodeProjectTests : IDisposable
{
    private const string Project = """
        <Project>
          <ItemGroup>
            <Stl Include="part.stl" Name="Plate" />
            <MachineDefinition Include="machines/mill.xml" />
            <MachineDefinition Include="machines/turn.xml" />
          </ItemGroup>
          <ToolSet Id="BenchTools" MachineDefinition="Bench">
            <Tool Id="1" ToolModel="mill-5" />
            <Tool Id="2" ToolModel="drill-8" />
          </ToolSet>
          <ToolSet Id="TurnTools" MachineDefinition="Carousel">
            <Tool Id="3" ToolModel="turn-3" />
            <Tool Id="4" ToolModel="drill-8" />
          </ToolSet>
          <Playlist>
            <Machining Id="slot" MachineDefinition="Bench" ToolSet="BenchTools">
              <InputModel Stl="Plate" />
              <GCode Include="slot.gcode" />
            </Machining>
            <Machining Id="drill" MachineDefinition="Bench" ToolSet="BenchTools">
              <InputModel Output="slot" Face="Bottom" />
              <GCode Include="hole.gcode" ToolId="2" />
            </Machining>
            <Machining Id="ring" MachineDefinition="Carousel" ToolSet="TurnTools">
              <InputModel Output="drill" Face="Front" />
              <GCode Include="ring.gcode" ToolId="3" />
            </Machining>
            <Machining Id="finish" MachineDefinition="Carousel" ToolSet="TurnTools">
              <InputModel Output="ring" Face="Right" />
              <GCode Include="hole.gcode" ToolId="4" />
            </Machining>
          </Playlist>
        </Project>
        """;

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    public GCodeProjectTests()
    {
        _directory.CreateSubdirectory("machines");
        Write("machines/mill.xml", """<MachineDefinition TypeId="Mill" Name="Bench" AxisX="30.5"/>""");
        Write("machines/turn.xml", """<MachineDefinition TypeId="Turn" Name="Carousel"/>""");
        Write("slot.gcode", "G91 G1 X2 Z-8\nM30\nG1 X40");
        Write("hole.gcode", "G81 X1 Y2 Z-3 R1\nG80");
        Write("ring.gcode", "G0 X2\nG1 Z-4");
        Write("part.stl", """
            solid tetrahedron
            facet normal 0 0 0 outer loop vertex 0 0 0 vertex 0 8 0 vertex 40 0 0 endloop endfacet
            facet normal 0 0 0 outer loop vertex 0 0 0 vertex 40 0 0 vertex 0 0 8 endloop endfacet
            facet normal 0 0 0 outer loop vertex 0 0 0 vertex 0 0 8 vertex 0 8 0 endloop endfacet
            facet normal 0 0 0 outer loop vertex 40 0 0 vertex 0 8 0 vertex 0 0 8 endloop endfacet
            endsolid tetrahedron
            """);
    }

    [Fact]
    public void Same_machine_restarts_at_clearance_without_cutting_between_steps()
    {
        Write("left.gcode", "G0 X-14 Y-2\nG1 Z-6");
        Write("right.gcode", "G0 X-7 Y-2\nG1 Z-6");
        var project = Load("""
            <Project>
              <ItemGroup>
                <Stl Include="part.stl" />
                <MachineDefinition Include="machines/mill.xml" />
              </ItemGroup>
              <ToolSet Id="BenchTools" MachineDefinition="Bench">
                <Tool Id="1" ToolModel="mill-2" />
              </ToolSet>
              <Playlist>
                <Machining Id="left" MachineDefinition="Bench" ToolSet="BenchTools">
                  <InputModel Stl="Stock" />
                  <GCode Include="left.gcode" />
                </Machining>
                <Machining Id="right" MachineDefinition="Bench" ToolSet="BenchTools">
                  <InputModel Output="left" />
                  <GCode Include="right.gcode" />
                </Machining>
              </Playlist>
            </Project>
            """);
        var stock = project.Model.Stock;
        var player = new ProgramPlayer(project);
        int original = stock.RemainingCells;
        player.Step();
        player.Step();
        Assert.Equal(1, player.MachiningIndex);
        Assert.Equal(MachineDefinition.Start, player.Position);
        Assert.Equal(1, player.NextLine);
        int afterFirst = stock.RemainingCells;
        Assert.True(afterFirst < original);
        player.Step();
        Assert.Equal(afterFirst, stock.RemainingCells);
        player.Step();
        Assert.True(player.IsComplete);
        Assert.True(stock.RemainingCells < afterFirst);
        var finished = stock.Cells.ToArray();

        player.Reset();
        Assert.Equal(original, stock.RemainingCells);
        double first = project.Playlist[0].Motions.Sum(m => m.Seconds);
        double halfRapid = project.Playlist[1].Motions[0].Seconds / 2;
        player.Advance(first + halfRapid);
        Assert.Equal(1, player.MachiningIndex);
        Assert.Equal(1, player.ActiveLine);
        Assert.Equal(new Vector3(-3.5f, -1, 6), player.Position);
        Assert.Equal(afterFirst, stock.RemainingCells);
        player.Advance(10);
        Assert.True(stock.Cells.SequenceEqual(finished));
    }

    [Fact]
    public void Resolves_relative_files_and_plans_each_use_in_order_on_the_same_model()
    {
        var project = Load(Project);
        Assert.Equal(Project, project.Source);
        Assert.Equal(Path.Combine(_directory.FullName, "sample.gcodeproj"), project.FilePath);
        Assert.Equal(Path.Combine(_directory.FullName, "part.stl"), project.ModelPath);
        Assert.Equal("part.stl", project.Model.Name);
        Assert.Equal(new Vector3(-20, -4, -8), project.Model.Stock.Min);
        Assert.Equal(new[] { "Bench", "Carousel" }, project.Machines.Select(d => d.Name));
        Assert.Equal(30.5f, project.Machines[0].AxisX);
        Assert.Equal(new[] { CutterKind.Mill, CutterKind.Drill, CutterKind.Turn, CutterKind.Drill },
            project.Playlist.Select(p => p.InitialTool.Cutter.Kind));
        var steps = project.Playlist;
        Assert.Equal(new[] { "slot", "drill", "ring", "finish" }, steps.Select(m => m.Id));
        Assert.Equal(new MachiningInput.Stl("Plate", StockFace.Top), steps[0].InputModel);
        Assert.Equal(new MachiningInput.Output("slot", StockFace.Bottom), steps[1].InputModel);
        Assert.Equal(new MachiningInput.Output("drill", StockFace.Front), steps[2].InputModel);
        Assert.Equal(new MachiningInput.Output("ring", StockFace.Right), steps[3].InputModel);
        Assert.Equal(new[] { "BenchTools", "TurnTools" }, project.ToolSets.Select(set => set.Id));
        Assert.Same(project.Machines[0], steps[0].MachineDefinition);
        Assert.Same(steps[0].MachineDefinition, steps[1].MachineDefinition);
        Assert.Same(project.Machines[1], steps[2].MachineDefinition);
        Assert.Same(steps[2].MachineDefinition, steps[3].MachineDefinition);
        Assert.Equal(new[] { 1, 2, 3, 4 }, steps.Select(p => p.InitialTool.Id));
        Assert.Equal(new Cutter(CutterKind.Mill, 3, 5, 18), steps[0].InitialTool.Cutter);
        Assert.Equal(new Cutter(CutterKind.Drill, 2, 8, 18), steps[1].InitialTool.Cutter);
        Assert.Equal(new Cutter(CutterKind.Turn, 1, 3, 18), steps[2].InitialTool.Cutter);
        Assert.Equal(2, project.ToolSets.Count);
        Assert.Same(project.ToolSets[0], steps[0].ToolSet);
        Assert.Same(steps[0].ToolSet, steps[1].ToolSet);
        Assert.Same(project.ToolSets[1], steps[3].ToolSet);
        Assert.Same(steps[1].ToolSet.Get(2), steps[1].InitialTool);
        Assert.Same(ToolLibrary.Get("drill-8"), steps[1].InitialTool.Model);
        Assert.Same(steps[1].InitialTool.Model, steps[3].InitialTool.Model);
        Assert.Equal("G81 X1 Y2 Z-3 R1\nG80", steps[3].GCode.Source);
        Assert.Equal(Path.Combine(_directory.FullName, "hole.gcode"), steps[3].GCode.FilePath);
        Assert.All(steps, step => Assert.Equal(MachineDefinition.Start, step.Motions[0].Start));
        Assert.Equal(new Vector3(2, 0, -2), steps[0].Motions[^1].End);
        Assert.Equal(steps[1].Motions.Select(m => m.End), steps[3].Motions.Select(m => m.End));
    }

    [Fact]
    public void A_machine_can_mount_several_sizes_of_the_same_kind()
    {
        var xml = Project.Replace("<Tool Id=\"2\"", "<Tool Id=\"6\" ToolModel=\"drill-3\" /><Tool Id=\"2\"");
        Write("slot.gcode", "T6 M6\nG81 X1 Y2 Z-3 R1\nG80");
        var project = Load(xml);
        var set = project.Playlist[0].ToolSet;
        Assert.Equal(new[] { "mill-5", "drill-3", "drill-8" }, set.Tools.Select(t => t.Model.Id));
        Assert.Same(set.Get(6), project.Playlist[0].Motions[^1].Tool);
        Assert.Same(set.Get(2), project.Playlist[1].InitialTool);
        Assert.Equal(1.5f, set.Get(6).Cutter.Radius);
        Assert.Equal(4f, set.Get(2).Cutter.Radius);
    }

    [Fact]
    public void Pending_project_and_program_edits_are_validated_without_writing_files()
    {
        var original = Load(Project);
        string xml = Project.Replace("mill-5", "mill-6").ReplaceLineEndings("\r\n");
        var edited = GCodeProject.Load(original.FilePath, original.FilePath, xml);
        Assert.Equal(xml, edited.Source);
        Assert.Equal("mill-6", edited.Playlist[0].InitialTool.Model.Id);
        Assert.Equal(Project, File.ReadAllText(original.FilePath));
        Assert.Throws<InvalidDataException>(() =>
            GCodeProject.Load(original.FilePath, original.FilePath, "<!DOCTYPE Project><Project/>"));

        string program = original.Playlist[1].GCode.FilePath;
        const string change = "G81 X1 Y2 Z-5 R1\r\nG80";
        var changed = GCodeProject.Load(original.FilePath, program, change);
        Assert.Equal(change, changed.Playlist[1].GCode.Source);
        Assert.Equal(change, changed.Playlist[3].GCode.Source);
        Assert.Equal(original.Playlist[1].GCode.Source, File.ReadAllText(program));
        Assert.Equal(original.Playlist[0].GCode.Source, changed.Playlist[0].GCode.Source);
        var error = Assert.Throws<InvalidDataException>(() => GCodeProject.Load(original.FilePath, program, "T2 M6"));
        Assert.Contains("Machining 4", error.Message);
        Assert.Contains("finish", error.Message);
        Assert.Contains("Carousel", error.Message);
        Assert.Contains("T2", error.Message);
    }

    [Theory]
    [InlineData("<Project/>", "ItemGroup")]
    [InlineData("<Project>", "Project")]
    [InlineData("<!DOCTYPE Project><Project/>", "DTD")]
    [InlineData("<Project><ItemGroup/><Playlist/></Project>", "Stl")]
    [InlineData("<Project><ItemGroup><Stl/><Stl/></ItemGroup><Playlist/></Project>", "Stl")]
    [InlineData("<Project><ItemGroup><Stl Include='part.stl'/></ItemGroup><Playlist/></Project>", "MachineDefinition")]
    [InlineData("<Project><ItemGroup><Stl Include='part.stl'/><MachineDefinition Include='machines/mill.xml'/></ItemGroup><Playlist/></Project>", "Machining")]
    public void Rejects_invalid_XML_and_missing_or_duplicate_items(string xml, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => Load(xml)).Message);

    [Theory]
    [InlineData(StockFace.Top)]
    [InlineData(StockFace.Bottom)]
    [InlineData(StockFace.Front)]
    [InlineData(StockFace.Back)]
    [InlineData(StockFace.Left)]
    [InlineData(StockFace.Right)]
    public void First_machining_can_mount_any_face_of_the_STL(StockFace face)
    {
        var project = Load(Project.Replace("Stl=\"Plate\"", $"Stl=\"Plate\" Face=\"{face}\""));
        Assert.Equal(new MachiningInput.Stl("Plate", face), project.Playlist[0].InputModel);
    }

    [Theory]
    [InlineData("Id=\"drill\"", "", "Id")]
    [InlineData("Id=\"drill\"", "Id=\"  \"", "Id")]
    [InlineData("Id=\"finish\"", "Id=\"slot\"", "Duplicate Machining")]
    [InlineData("MachineDefinition=\"Bench\" ToolSet=", "ToolSet=", "MachineDefinition")]
    [InlineData("MachineDefinition=\"Bench\" ToolSet=", "MachineDefinition=\"Missing\" ToolSet=", "Missing")]
    [InlineData("ToolSet=\"BenchTools\"", "", "ToolSet")]
    [InlineData("ToolSet=\"BenchTools\"", "ToolSet=\"benchtools\"", "Unknown ToolSet")]
    [InlineData("ToolSet=\"BenchTools\"", "ToolSet=\"TurnTools\"", "belongs to 'Carousel'")]
    [InlineData("<InputModel Stl=\"Plate\" />", "", "InputModel")]
    [InlineData("<InputModel Stl=\"Plate\" />", "<InputModel/><InputModel/>", "InputModel")]
    [InlineData("<GCode Include=\"slot.gcode\" />", "", "GCode")]
    [InlineData("<GCode Include=\"slot.gcode\" />", "<GCode/><GCode/>", "GCode")]
    [InlineData("Include=\"slot.gcode\"", "", "Include")]
    [InlineData("<Playlist>", "<Playlist><Pass Include='slot.gcode'/>", "Machining")]
    public void Each_machining_requires_an_id_machine_matching_tool_set_input_and_program(
        string from, string to, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => Load(Project.Replace(from, to))).Message);

    [Theory]
    [InlineData("Stl=\"Plate\"", "Output=\"finish\"", "Machining 1", "Stl")]
    [InlineData("Stl=\"Plate\"", "Stl=\"Plate\" Output=\"slot\"", "Machining 1", "Stl")]
    [InlineData("Stl=\"Plate\"", "", "Machining 1", "Stl")]
    [InlineData("Output=\"slot\"", "", "Machining 2", "Output")]
    [InlineData("Output=\"slot\"", "Stl=\"Plate\"", "Machining 2", "Output='slot'")]
    [InlineData("Output=\"slot\"", "Stl=\"Plate\" Output=\"slot\"", "Machining 2", "Output='slot'")]
    [InlineData("Output=\"slot\"", "Output=\"drill\"", "Machining 2", "Output='slot'")]
    [InlineData("Output=\"slot\"", "Output=\"ring\"", "Machining 2", "Output='slot'")]
    [InlineData("Output=\"slot\"", "Output=\"Slot\"", "Machining 2", "Output='slot'")]
    [InlineData("Output=\"drill\"", "Output=\"slot\"", "Machining 3", "Output='drill'")]
    [InlineData("Output=\"ring\"", "Output=\"missing\"", "Machining 4", "Output='ring'")]
    [InlineData("Face=\"Bottom\"", "Face=\"bottom\"", "Machining 2", "Face")]
    [InlineData("Face=\"Bottom\"", "Face=\"1\"", "Machining 2", "Face")]
    [InlineData("Face=\"Bottom\"", "Face=\"Left, Right\"", "Machining 2", "Face")]
    public void Invalid_model_chain_reports_the_setup_and_required_input(
        string from, string to, string setup, string reason)
    {
        string message = Assert.Throws<InvalidDataException>(() => Load(Project.Replace(from, to))).Message;
        Assert.Contains(setup, message);
        Assert.Contains(reason, message);
    }

    [Theory]
    [InlineData("machines/turn.xml", "machines/mill.xml", "Duplicate")]
    [InlineData("Stl=\"Plate\"", "Stl=\"Other\"", "Plate")]
    [InlineData("MachineDefinition=\"Carousel\"", "MachineDefinition=\"Unknown\"", "Unknown")]
    [InlineData("turn-3", "mill-6", "Carousel")]
    [InlineData("mill-5", "turn-6", "Bench")]
    [InlineData("drill-8", "custom-drill", "custom-drill")]
    [InlineData("ToolModel", "ToolModle", "ToolModle")]
    [InlineData("Tool Id=\"2\"", "Tool Id=\"1\"", "Duplicate")]
    [InlineData("Tool Id=\"4\"", "Tool Id=\"2\"", "Duplicate")]
    [InlineData("Tool Id=\"2\"", "Tool Id=\"0\"", "positive integer")]
    [InlineData("Tool Id=\"2\"", "Tool Id=\"1.5\"", "positive integer")]
    [InlineData("ToolId=\"2\"", "ToolId=\"-1\"", "positive integer")]
    [InlineData("ToolId=\"2\"", "ToolId=\"4\"", "Bench")]
    [InlineData("ToolId=\"3\"", "ToolId=\"999\"", "T999")]
    [InlineData("ToolId=\"3\"", "Tool=\"Turn\" Diameter=\"6\"", "Tool")]
    [InlineData("Id=\"TurnTools\"", "Id=\"BenchTools\"", "Duplicate ToolSet")]
    [InlineData("Id=\"TurnTools\"", "", "Id")]
    [InlineData("<Playlist>", "<ToolSet Id='More' MachineDefinition='Bench'><Tool Id='5' ToolModel='mill-2'/></ToolSet><Playlist>", "Duplicate ToolSet")]
    [InlineData("slot.gcode", "missing.gcode", "missing.gcode")]
    public void Rejects_bad_references_and_invalid_tool_settings(string from, string to, string reason) =>
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => Load(Project.Replace(from, to))).Message);

    [Theory]
    [InlineData("", "Unknown ToolSet")]
    [InlineData("<ToolSet Id='BenchTools' MachineDefinition='Bench'/>", "at least one Tool")]
    public void Used_machine_requires_a_nonempty_tool_set(string replacement, string reason)
    {
        int first = Project.IndexOf("<ToolSet", StringComparison.Ordinal);
        int second = Project.IndexOf("<ToolSet", first + 1, StringComparison.Ordinal);
        string xml = Project[..first] + replacement + Project[second..];
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => Load(xml)).Message);
    }

    [Theory]
    [InlineData("""<MachineDefinition Name="Bench" TypeId="Drill" />""")]
    [InlineData("""<MachineDefinition Name="Bench" TypeId="Mill" AxisX="0" />""")]
    [InlineData("""<MachineDefinition Name="Bench" TypeId="Mill" XAxis="3" />""")]
    [InlineData("""<MachineDefinition Name="" TypeId="Mill" />""")]
    public void Invalid_definition_names_its_file(string definition)
    {
        Write("machines/mill.xml", definition);
        Assert.Contains("mill.xml", Assert.Throws<InvalidDataException>(() => Load(Project)).Message);
    }

    [Theory]
    [InlineData("G90\nG0 Y", "Line 2")]
    [InlineData("G0 X31", "Line 1")]
    [InlineData("; empty", "no executable blocks")]
    public void Invalid_later_program_identifies_machining_and_source(string program, string reason)
    {
        Write("hole.gcode", program);
        string message = Assert.Throws<InvalidDataException>(() => Load(Project)).Message;
        Assert.Contains("Machining 2", message);
        Assert.Contains("drill", message);
        Assert.Contains("hole.gcode", message);
        Assert.Contains(reason, message);
    }

    private GCodeProject Load(string xml)
    {
        Write("sample.gcodeproj", xml);
        return GCodeProject.Load(Path.Combine(_directory.FullName, "sample.gcodeproj"));
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_directory.FullName, file), text);

    public void Dispose() => _directory.Delete(recursive: true);
}
