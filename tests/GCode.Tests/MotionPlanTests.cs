using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class MotionPlanTests
{
    [Fact]
    public void Drilling_and_retracting_keep_physical_lines_and_stop_at_program_end()
    {
        var plan = Plan("G90 G21\n; hole\nG0 X10 Y5\nG1 Z-4 F120\nG0 Z6\nM30\nG1 Z-8", new(0, 0, 6));

        Assert.Equal(new[] { 1, 3, 4, 5, 6 }, plan.Select(m => m.LineNumber));
        Assert.True(plan[0].Seconds > 0);
        Assert.True(plan[1].Rapid);
        Assert.Equal(new Motion(4, new(10, 5, 6), new(10, 5, -4), 5, false), plan[2]);
        Assert.Equal(new Vector3(10, 5, 6), plan[3].End);
        Assert.True(plan[3].Rapid);
        Assert.True(plan[3].Seconds < plan[2].Seconds);
        Assert.Equal(plan[3].End, plan[4].End);
    }

    [Fact]
    public void Relative_moves_preserve_omitted_axes_and_feed_across_unit_changes()
    {
        var plan = Plan("F60 G20 G1 G91 X1\nY-1\nG21 G90 X0\nG4 P0.75\nZ0", new(0, 0, 3));

        Assert.Equal(new Vector3(25.4f, -25.4f, 3), plan[1].End);
        Assert.Equal(new Vector3(0, -25.4f, 3), plan[2].End);
        Assert.All(plan.Take(3), move => Assert.Equal(1d, move.Seconds, 5));
        Assert.Equal(0.75, plan[3].Seconds);
        Assert.False(plan[4].Rapid);
        Assert.Equal(new Vector3(0, -25.4f, 0), plan[4].End);
    }

    [Fact]
    public void G81_reuses_depth_and_retract_plane_until_cancelled()
    {
        var plan = Plan("G81 X10 Y1 R2 Z-6 F60\nG99 X20\nG80\nG0 Z10", new(0, 0, 5));

        Assert.Equal(new[] { 5f, 2f, -6f, 5f, 5f, 2f, -6f, 2f, 2f, 10f }, plan.Select(m => m.End.Z));
        Assert.Equal(new Motion(1, new(10, 1, 2), new(10, 1, -6), 8, false), plan[2]);
        Assert.Equal(new Motion(2, new(20, 1, 2), new(20, 1, -6), 8, false), plan[6]);
        Assert.True(plan[7].Rapid);
    }

    [Fact]
    public void Relative_drilling_clears_the_stock_before_lateral_motion_and_repeats()
    {
        var plan = Plan("G91 G81 R2 Z-5 X4 L2");

        Assert.Equal(new Vector3(0, 0, 2), plan[0].End);
        Assert.Equal(new[] { new Vector3(4, 0, -3), new Vector3(8, 0, -3) },
            plan.Where(m => !m.Rapid).Select(m => m.End));
        Assert.Equal(new Vector3(8, 0, 2), plan[^1].End);
    }

    [Theory]
    [InlineData("G2", -1)]
    [InlineData("G3", 1)]
    public void Arc_segments_follow_the_requested_direction_and_share_the_source_line(string code, int direction)
    {
        var plan = Plan($"\n{code} X-10 Y0 I-10 J0 Z-2", new(10, 0, 0));
        Assert.True(plan.Count > 10);
        Assert.Equal(new Vector3(-10, 0, -2), plan[^1].End);
        Assert.All(plan, m =>
        {
            Assert.Equal(2, m.LineNumber);
            Assert.False(m.Rapid);
            Assert.True(m.End.Y * direction >= 0);
            Assert.Equal(10, new Vector2(m.End.X, m.End.Y).Length(), 4);
            Assert.True(m.End.Z < m.Start.Z);
        });
    }

    [Fact]
    public void An_arc_with_only_center_offsets_traces_a_full_circle()
    {
        var plan = Plan("G3 I-5 F60", new(5, 0, 0));
        Assert.Equal(plan[0].Start, plan[^1].End);
        Assert.InRange(plan.Sum(m => m.Seconds), 31.39, 31.42);
    }

    [Theory]
    [InlineData("G18 G2 X5 I2")]
    [InlineData("G2 X5 I1")]
    [InlineData("G3 X10 R8")]
    [InlineData("G81 X10 Z-4")]
    [InlineData("G81 X10 R1 Z2")]
    [InlineData("G80 X1")]
    [InlineData("G1 X1 F0")]
    [InlineData("G0 G1 Z1")]
    [InlineData("G90 G91 X1")]
    [InlineData("G38.2 Z-2")]
    [InlineData("G1 A30")]
    public void Invalid_or_unsupported_geometry_reports_the_source_line(string invalid)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Plan($"G90\n\n{invalid}"));
        Assert.StartsWith("Line 3:", error.Message);
    }

    private static IReadOnlyList<Motion> Plan(string code, Vector3 start = default) =>
        MotionPlan.Create(GCodeParser.Parse(code), start);
}
