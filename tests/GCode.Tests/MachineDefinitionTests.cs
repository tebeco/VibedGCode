using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class MachineDefinitionTests
{
    private static readonly Cutter TurningTool = new(CutterKind.Turn, 1, 3, 10);
    private static readonly Cutter Drill = new(CutterKind.Drill, 2, 4, 10);

    [Fact]
    public void Drilling_on_either_machine_uses_the_same_XYZ_path()
    {
        Assert.Equal(new[] { "Mill", "Turn" }, MachineType.All.Select(type => type.Id));
        var program = GCodeParser.Parse("G99 G81 X4 Y-5 R1 Z-8 F240\nX-4 Y5\nG80");
        var mill = MachineDefinition.VerticalMill.CreatePlan(program, Drill, MachineDefinition.Start);
        var turn = MachineDefinition.VerticalTurn.CreatePlan(program, Drill, MachineDefinition.Start);
        Assert.Equal(mill.ToArray(), turn);
        Assert.Equal(new Vector3(-4, 5, 1), turn[^1].End);
    }

    [Theory]
    [InlineData("G2", 1)]
    [InlineData("G3", -1)]
    public void Turning_arcs_follow_the_XZ_profile_about_the_Y_axis(string command, int sign)
    {
        var program = GCodeParser.Parse($"G18 {command} X4 Z-6 I-3 K-3");
        var plan = MachineDefinition.VerticalTurn.CreatePlan(program, TurningTool, new(10, 0, 0));
        Assert.True(plan.Count > 10);
        Assert.All(plan, motion =>
        {
            Assert.Equal(0, motion.End.Y);
            Assert.Equal(18, (motion.End - new Vector3(7, 0, -3)).LengthSquared(), 4);
            Assert.True(sign * (motion.End.Z + 3 - (motion.End.X - 7)) >= 0);
        });
        Assert.Equal(new Vector3(4, 0, -6), plan[^1].End);
    }

    [Fact]
    public void Definition_limits_include_intermediate_positions_in_converted_units()
    {
        var small = new MachineDefinition("Mill", "Small", axisX: 40);
        var large = new MachineDefinition("Mill", "Large", axisX: 80);
        var program = GCodeParser.Parse("G20\nG3 I1"); // Returns to X0 after passing X50.8.
        var error = Assert.Throws<InvalidOperationException>(() =>
            small.CreatePlan(program, Drill, MachineDefinition.Start));
        Assert.Contains("Line 2", error.Message);
        Assert.Contains("Small", error.Message);
        Assert.Equal(MachineDefinition.Start, large.CreatePlan(program, Drill, MachineDefinition.Start)[^1].End);
    }

    [Theory]
    [InlineData("G1 Y1")]
    [InlineData("G81 X4 Z-5 R1")]
    [InlineData("G17 G2 I3")]
    [InlineData("G3 J3")]
    public void Turning_rejects_non_profile_motion_before_cutting(string block)
    {
        var program = GCodeParser.Parse($"G0 X2\n{block}");
        var error = Assert.Throws<InvalidOperationException>(() =>
            MachineDefinition.VerticalTurn.CreatePlan(program, TurningTool, MachineDefinition.Start));
        Assert.Contains("Line 2", error.Message);
    }
}
